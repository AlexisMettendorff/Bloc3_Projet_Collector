using System.Text.Json.Serialization;
using Collector.Notifications.Api.Features;
using Collector.Notifications.Api.Infrastructure;
using Collector.Notifications.Api.Messaging;
using Collector.ServiceDefaults.Hosting;
using Collector.ServiceDefaults.Messaging;
using Collector.ServiceDefaults.Observability;
using Collector.ServiceDefaults.Security;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// --- Persistance : base propre au service (abonnements, notifications, messages traités) ---
builder.Services.AddDbContext<NotificationsDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Notifications"), npgsql => npgsql.ConfigureDataSource(ds =>
    {
        // Pool nommé (R-08) : les métriques Npgsql n'exposent plus l'hôte, la base et l'utilisateur ;
        // le nom d'application identifie aussi le service dans pg_stat_activity
        ds.Name = "notifications-api";
        ds.ConnectionStringBuilder.ApplicationName ??= "notifications-api";
        // R-12 : en Kubernetes, identifiants lus dans des fichiers (mot de passe relu à chaque connexion)
        ds.UseCollectorSecretFiles(builder.Configuration);
    }))
    .UseSnakeCaseNamingConvention());

// --- Observabilité : traces et métriques OpenTelemetry (export OTLP si configuré) ---
builder.AddCollectorObservability(NotificationsTelemetry.Name, NotificationsTelemetry.Name);
builder.Services.AddSingleton<NotificationsTelemetry>();

// --- Messagerie : consommation de ItemPriceChanged sur la file du service ---
builder.Services.AddCollectorRabbitMq();
builder.Services.Configure<ConsumerOptions>(builder.Configuration.GetSection("Consumer"));
builder.Services.AddScoped<PriceChangedHandler>();
builder.Services.AddHostedService<PriceChangedConsumer>();

// --- Sécurité : même realm Keycloak et même audience que Catalog ---
builder.Services.AddCollectorAuthentication(builder.Configuration);

// --- API ---
builder.Services.AddCollectorProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHealthChecks().AddDbContextCheck<NotificationsDbContext>(tags: [HostingExtensions.ReadyTag]);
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
app.MapNotificationEndpoints();

// Migrations : au démarrage en développement ; en Kubernetes, par un Job unique (--migrate-only)
var migrateOnly = args.Contains("--migrate-only");
if (migrateOnly || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Database.MigrateAsync();
}

if (!migrateOnly)
{
    await app.RunAsync();
}
