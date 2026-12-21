using Collector.Catalog.Api;
using Collector.Catalog.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Collector.Testing;

/// <summary>
/// Héberge l'API Catalog en mémoire, branchée sur un vrai PostgreSQL 18 éphémère (Testcontainers).
/// Les migrations EF Core sont appliquées au démarrage, comme en environnement réel.
/// </summary>
/// <param name="rabbitMqUri">
/// URI AMQP du broker ; <c>null</c> désactive la publication de l'outbox (tests sans messagerie).
/// </param>
public sealed class CatalogApiFactory(string? rabbitMqUri = null) : WebApplicationFactory<ApiMarker>
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithDatabase("catalog")
        .WithUsername("catalog_app")
        .WithPassword("test-only-pwd")
        .Build();

    public async Task StartAsync()
    {
        await _postgres.StartAsync();
        // Démarre l'hôte (et applique les migrations) une seule fois
        _ = Server;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Catalog", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("ConnectionStrings:RabbitMq", rabbitMqUri ?? string.Empty);
        builder.UseSetting("Outbox:Enabled", (rabbitMqUri is not null).ToString());
        builder.UseSetting("Outbox:PollingInterval", "00:00:00.100");
        builder.UseSetting("Outbox:MaxRetryDelay", "00:00:01");
        // Les tests partagent un hôte et écrivent beaucoup avec les mêmes comptes : limite par utilisateur relevée
        // (RateLimitingTests la réduit pour la vérifier)
        builder.UseSetting("RateLimiting:UserWrites:PermitLimit", "100000");
        TestAuthentication.Configure(builder);
    }

    /// <summary>Chaîne de connexion complète (identifiants compris) de la base de test.</summary>
    public string DatabaseConnectionString => _postgres.GetConnectionString();

    public HttpClient CreateClientFor(TestUser? user) => TestAuthentication.Authorize(CreateClient(), user);

    public async Task<T> WithDbAsync<T>(Func<CatalogDbContext, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        return await action(db);
    }

    public Task WithDbAsync(Func<CatalogDbContext, Task> action) =>
        WithDbAsync(async db =>
        {
            await action(db);
            return true;
        });

    /// <summary>Remet la base dans l'état initial (catégories seulement) entre deux tests.</summary>
    public Task ResetDatabaseAsync() =>
        WithDbAsync(db => db.Database.ExecuteSqlRawAsync("TRUNCATE items, price_changes, outbox_messages CASCADE"));

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
