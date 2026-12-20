using Collector.Notifications.Api;
using Collector.Notifications.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Collector.Testing;

/// <summary>
/// Héberge l'API Notifications en mémoire, avec sa propre base PostgreSQL éphémère et son consommateur
/// RabbitMQ connecté au broker de test avec le compte <c>notifications</c> (lecture de sa seule file).
/// </summary>
public sealed class NotificationsApiFactory(string rabbitMqUri) : WebApplicationFactory<ApiMarker>
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18.7-alpine")
        .WithDatabase("notifications")
        .WithUsername("notifications_app")
        .WithPassword("test-only-pwd")
        .Build();

    public async Task StartAsync()
    {
        await _postgres.StartAsync();
        _ = Server;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Notifications", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", rabbitMqUri);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        // Les tests partagent un hôte et écrivent beaucoup avec les mêmes comptes : limite par utilisateur relevée
        // (RateLimitingTests la réduit pour la vérifier)
        builder.UseSetting("RateLimiting:UserWrites:PermitLimit", "100000");
        TestAuthentication.Configure(builder);
    }

    public HttpClient CreateClientFor(TestUser? user) => TestAuthentication.Authorize(CreateClient(), user);

    public async Task<T> WithDbAsync<T>(Func<NotificationsDbContext, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        return await action(db);
    }

    public Task ResetDatabaseAsync() =>
        WithDbAsync(db => db.Database.ExecuteSqlRawAsync("TRUNCATE subscriptions, notifications, processed_messages"));

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}
