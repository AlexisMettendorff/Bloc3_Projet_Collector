using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Collector.Contracts.Events;
using Collector.Notifications.Api.Features;
using Collector.Testing;

namespace Collector.Notifications.IntegrationTests;

/// <summary>Service Notifications + sa base PostgreSQL + RabbitMQ (topologie de développement), partagés par les tests.</summary>
public sealed class NotificationsApiFixture : IAsyncLifetime
{
    public RabbitMqTestBroker Broker { get; } = new();
    public NotificationsApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Broker.StartAsync();
        Factory = new NotificationsApiFactory(Broker.UriFor(RabbitMqTestBroker.Notifications));
        await Factory.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Broker.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class NotificationsApiTestGroup : ICollectionFixture<NotificationsApiFixture>
{
    public const string Name = "Notifications API";
}

[Collection(NotificationsApiTestGroup.Name)]
public abstract class NotificationsApiTestBase(NotificationsApiFixture fixture) : IAsyncLifetime
{
    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    protected NotificationsApiFactory Api { get; } = fixture.Factory;
    protected RabbitMqTestBroker Broker { get; } = fixture.Broker;

    public async Task InitializeAsync()
    {
        await Api.ResetDatabaseAsync();
        await Broker.PurgeAllAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    protected async Task FollowAsync(TestUser buyer, Guid itemId)
    {
        using var client = Api.CreateClientFor(buyer);
        using var response = await client.PutAsync(new Uri($"/api/subscriptions/items/{itemId}", UriKind.Relative), null);
        response.EnsureSuccessStatusCode();
    }

    protected async Task<PagedResult<NotificationView>> NotificationsOfAsync(TestUser buyer)
    {
        using var client = Api.CreateClientFor(buyer);
        return (await client.GetFromJsonAsync<PagedResult<NotificationView>>("/api/me/notifications", Json))!;
    }

    protected static ItemPriceChanged PriceChange(Guid itemId, decimal from = 120m, decimal to = 95m) =>
        new(itemId, TestUsers.Alice.Id, "Figurine Boba Fett 1979", from, to, "EUR", DateTimeOffset.UtcNow);

    protected Task PublishAsync(ItemPriceChanged @event, Guid? messageId = null) =>
        Broker.PublishAsync(
            ItemPriceChanged.RoutingKey,
            JsonSerializer.Serialize(@event, JsonSerializerOptions.Web),
            (messageId ?? Guid.CreateVersion7()).ToString());
}
