using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Collector.Catalog.Api.Features.Items;
using Collector.Contracts.Events;
using Collector.Testing;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client.Exceptions;

namespace Collector.Catalog.IntegrationTests;

/// <summary>API Catalog avec publication de l'outbox vers un vrai RabbitMQ (topologie de développement).</summary>
public sealed class MessagingFixture : IAsyncLifetime
{
    public RabbitMqTestBroker Broker { get; } = new();
    public CatalogApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Broker.StartAsync();
        Factory = new CatalogApiFactory(Broker.UriFor(RabbitMqTestBroker.Catalog));
        await Factory.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Broker.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class MessagingTestGroup : ICollectionFixture<MessagingFixture>
{
    public const string Name = "Catalog API + RabbitMQ";
}

[Collection(MessagingTestGroup.Name)]
public sealed class OutboxPublishingTests(MessagingFixture fixture) : IAsyncLifetime
{
    private CatalogApiFactory Api => fixture.Factory;
    private RabbitMqTestBroker Broker => fixture.Broker;

    public async Task InitializeAsync()
    {
        await Api.ResetDatabaseAsync();
        await Broker.PurgeAllAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<Guid> CreateItemAndChangePriceAsync(CatalogApiFactory api, decimal from, decimal to)
    {
        using var client = api.CreateClientFor(TestUsers.Alice);
        using var created = await client.PostAsJsonAsync("/api/items", ItemRequests.Valid(price: from));
        var itemId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var changed = await client.PatchAsJsonAsync($"/api/items/{itemId}/price", new ChangePriceRequest(to));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        return itemId;
    }

    [Fact]
    public async Task Price_change_is_published_to_every_bound_queue_then_marked_as_published()
    {
        var itemId = await CreateItemAndChangePriceAsync(Api, 120m, 95m);

        // Lu avec le compte de l'anti-fraude, qui n'a accès qu'à sa propre file
        var message = await Broker.WaitForMessageAsync(RabbitMqTestBroker.FraudQueue, RabbitMqTestBroker.Fraud);

        Assert.NotNull(message);
        Assert.Equal((nameof(ItemPriceChanged), "application/json", true), (message.Type, message.ContentType, message.Persistent));
        var @event = JsonSerializer.Deserialize<ItemPriceChanged>(message.Body, JsonSerializerOptions.Web)!;
        Assert.Equal((itemId, TestUsers.Alice.Id, 120m, 95m, "EUR"),
            (@event.ItemId, @event.SellerId, @event.OldPrice, @event.NewPrice, @event.Currency));
        Assert.Equal(1u, await Broker.MessageCountAsync(RabbitMqTestBroker.NotificationsQueue));

        var outbox = await Api.WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync());
        Assert.Equal(outbox.Id.ToString(), message.MessageId);
        Assert.True(await Eventually.TrueAsync(async () =>
            await Api.WithDbAsync(db => db.OutboxMessages.AllAsync(m => m.PublishedAt != null))));
    }

    [Fact]
    public async Task Broker_outage_does_not_block_the_price_change_and_the_event_stays_pending()
    {
        // Port fermé : le broker est injoignable pendant tout le test
        await using var isolated = new CatalogApiFactory("amqp://catalog:none@127.0.0.1:1/collector");
        await isolated.StartAsync();

        await CreateItemAndChangePriceAsync(isolated, 120m, 95m);

        Assert.True(await Eventually.TrueAsync(async () =>
            await isolated.WithDbAsync(db => db.OutboxMessages.AnyAsync(m => m.Attempts > 0))));
        var pending = await isolated.WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync());
        Assert.Null(pending.PublishedAt);
        Assert.Equal(1, await isolated.WithDbAsync(db => db.PriceChanges.CountAsync()));
    }

    [Fact]
    public async Task Catalog_account_cannot_read_any_queue()
    {
        await using var connection = await Broker.ConnectAsync(RabbitMqTestBroker.Catalog);
        await using var channel = await connection.CreateChannelAsync();

        var refused = await Assert.ThrowsAsync<OperationInterruptedException>(() =>
            channel.BasicGetAsync(RabbitMqTestBroker.FraudQueue, autoAck: true));

        Assert.Equal((ushort)403, refused.ShutdownReason!.ReplyCode);
    }
}
