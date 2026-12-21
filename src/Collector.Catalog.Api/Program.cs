using System.Text.Json.Serialization;
using Collector.Catalog.Api.Features.Categories;
using Collector.Catalog.Api.Features.Items;
using Collector.Catalog.Api.Infrastructure;
using Collector.Catalog.Api.Infrastructure.Outbox;
using Collector.ServiceDefaults.Hosting;
using Collector.ServiceDefaults.Messaging;
using Collector.ServiceDefaults.Observability;
using Collector.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// --- Persistance : PostgreSQL via EF Core, nommage snake_case ---
builder.Services.AddDbContext<CatalogDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Catalog"), npgsql => npgsql.ConfigureDataSource(ds =>
    {
        // Pool nommé (R-08) : les métriques Npgsql n'exposent plus l'hôte, la base et l'utilisateur ;
        // le nom d'application identifie aussi le service dans pg_stat_activity
        ds.Name = "catalog-api";
        ds.ConnectionStringBuilder.ApplicationName ??= "catalog-api";
        // R-12 : en Kubernetes, identifiants lus dans des fichiers (mot de passe relu à chaque connexion)
        ds.UseCollectorSecretFiles(builder.Configuration);
    }))
    .UseSnakeCaseNamingConvention());

// --- Observabilité : traces et métriques OpenTelemetry (export OTLP si configuré) ---
builder.AddCollectorObservability(CatalogTelemetry.Name, CatalogTelemetry.Name);
builder.Services.AddSingleton<CatalogTelemetry>();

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
builder.Services.AddCollectorRateLimiting(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseCollectorSecurityHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseAuthentication();
app.UseAuthorization();
app.UseCollectorRateLimiting();

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("OpenApi:Enabled"))
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapCollectorHealthChecks();
app.MapCategoryEndpoints();
app.MapItemEndpoints();

// Migrations : au démarrage en développement ; en Kubernetes, par un Job unique (--migrate-only)
// exécuté avant le déploiement, pour éviter que plusieurs réplicas migrent en même temps
var migrateOnly = args.Contains("--migrate-only");
if (migrateOnly || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
}

if (!migrateOnly)
{
    await app.RunAsync();
}
