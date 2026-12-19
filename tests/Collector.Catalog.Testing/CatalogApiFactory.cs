using System.Net.Http.Headers;
using Collector.Catalog.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Collector.Catalog.Testing;

/// <summary>
/// Héberge l'API Catalog en mémoire, branchée sur un vrai PostgreSQL 18 éphémère (Testcontainers).
/// Les migrations EF Core sont appliquées au démarrage, comme en environnement réel.
/// </summary>
public sealed class CatalogApiFactory : WebApplicationFactory<Program>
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
        builder.UseSetting("Auth:Authority", string.Empty);
        builder.UseSetting("Auth:Audience", TestTokens.Audience);

        builder.ConfigureTestServices(services =>
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
            {
                // Remplace la découverte OIDC de Keycloak par la clé de test ; le reste de la validation est inchangé
                o.TokenValidationParameters.ValidIssuer = TestTokens.Issuer;
                o.TokenValidationParameters.IssuerSigningKey = TestTokens.SigningKey;
            }));
    }

    public HttpClient CreateClientFor(TestUser? user)
    {
        var client = CreateClient();
        if (user is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(user));
        }

        return client;
    }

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
