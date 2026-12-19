using System.Text.Json.Serialization;
using Collector.Catalog.Api.Features.Categories;
using Collector.Catalog.Api.Features.Items;
using Collector.Catalog.Api.Infrastructure;
using Collector.Catalog.Api.Infrastructure.Outbox;
using Collector.ServiceDefaults.Hosting;
using Collector.ServiceDefaults.Messaging;
using Collector.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// --- Persistance : PostgreSQL via EF Core, nommage snake_case ---
builder.Services.AddDbContext<CatalogDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Catalog"))
    .UseSnakeCaseNamingConvention());

// --- Messagerie : publication des événements de l'outbox sur RabbitMQ (tâche de fond) ---
builder.Services.AddCollectorRabbitMq();
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection("Outbox"));
builder.Services.AddHostedService<OutboxPublisher>();

// --- Sécurité : authentification Keycloak (OIDC/JWT) et autorisation par rôle ---
builder.Services.AddCollectorAuthentication(builder.Configuration);

// --- API ---
builder.Services.AddCollectorProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);

// --- Sondes Kubernetes : readiness avec la base uniquement ---
// RabbitMQ n'en fait pas partie : grâce à l'outbox, le service reste utilisable si le broker est indisponible.
builder.Services.AddHealthChecks().AddDbContextCheck<CatalogDbContext>(tags: [HostingExtensions.ReadyTag]);
builder.Services.AddCollectorForwardedHeaders();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("OpenApi:Enabled"))
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapCollectorHealthChecks();
app.MapCategoryEndpoints();
app.MapItemEndpoints();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
}

await app.RunAsync();
