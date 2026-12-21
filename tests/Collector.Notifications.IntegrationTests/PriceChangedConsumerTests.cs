using System.Text;
using Collector.Contracts.Events;
using Collector.Testing;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Collector.Notifications.IntegrationTests;

/// <summary>Consommation réelle depuis RabbitMQ : notification des abonnés, idempotence, dead-letter queue.</summary>
public sealed class PriceChangedConsumerTests(NotificationsApiFixture fixture) : NotificationsApiTestBase(fixture)
{
    [Fact]
    public async Task Every_follower_is_notified_and_nobody_else()
    {
        var itemId = Guid.CreateVersion7();
        await FollowAsync(TestUsers.Claire, itemId);
        await FollowAsync(TestUsers.David, itemId);
        await FollowAsync(TestUsers.Emma, Guid.CreateVersion7());

        await PublishAsync(PriceChange(itemId, 120m, 95m));

        Assert.True(await Eventually.TrueAsync(async () => (await NotificationsOfAsync(TestUsers.David)).TotalCount == 1));
        var notification = Assert.Single((await NotificationsOfAsync(TestUsers.Claire)).Items);
        Assert.Equal((itemId, "Figurine Boba Fett 1979", 120m, 95m, "EUR"),
            (notification.ItemId, notification.ItemTitle, notification.OldPrice, notification.NewPrice, notification.Currency));
        Assert.Equal(0, (await NotificationsOfAsync(TestUsers.Emma)).TotalCount);
    }

    [Fact]
    public async Task Seller_following_own_item_is_not_notified()
    {
        var itemId = Guid.CreateVersion7();
        await FollowAsync(TestUsers.Alice, itemId);
        await FollowAsync(TestUsers.Claire, itemId);

        await PublishAsync(PriceChange(itemId));

        Assert.True(await Eventually.TrueAsync(async () => (await NotificationsOfAsync(TestUsers.Claire)).TotalCount == 1));
        Assert.Equal(0, (await NotificationsOfAsync(TestUsers.Alice)).TotalCount);
    }

    [Fact]
    public async Task Message_delivered_twice_produces_a_single_notification()
    {
        var itemId = Guid.CreateVersion7();
        await FollowAsync(TestUsers.Claire, itemId);
        var messageId = Guid.CreateVersion7();
        var @event = PriceChange(itemId);

        await PublishAsync(@event, messageId);
        await PublishAsync(@event, messageId);

        // Les deux livraisons sont acquittées (file vide), une seule a produit une notification
        Assert.True(await Eventually.TrueAsync(async () =>
            await Broker.MessageCountAsync(RabbitMqTestBroker.NotificationsQueue) == 0
            && await Api.WithDbAsync(db => db.ProcessedMessages.CountAsync()) == 1));
        await Task.Delay(500);
        Assert.Equal(1, (await NotificationsOfAsync(TestUsers.Claire)).TotalCount);
    }

    [Theory]
    [InlineData("{ pas du json", true)]
    [InlineData("""{"itemId":"00000000-0000-0000-0000-000000000000","sellerId":"x","currency":"EUR"}""", true)]
    [InlineData("""{"itemId":"0193e5a0-0000-7000-8000-000000000001","sellerId":"x","oldPrice":1,"newPrice":2,"currency":"EUR"}""", false)]
    public async Task Invalid_message_goes_to_the_dead_letter_queue(string body, bool withMessageId)
    {
        var messageId = Guid.CreateVersion7().ToString();

        await Broker.PublishAsync(ItemPriceChanged.RoutingKey, body, withMessageId ? messageId : null);

        var deadLetter = await Broker.WaitForMessageAsync(RabbitMqTestBroker.DeadLetterQueue, RabbitMqTestBroker.Admin);
        Assert.NotNull(deadLetter);
        Assert.Equal(body, deadLetter.Body);
        Assert.Equal(0, await Api.WithDbAsync(db => db.Notifications.CountAsync()));
    }

    [Fact]
    public async Task Event_without_title_from_an_older_publisher_is_still_processed()
    {
        var itemId = Guid.CreateVersion7();
        await FollowAsync(TestUsers.Claire, itemId);
        var legacy = $$"""{"itemId":"{{itemId}}","sellerId":"{{TestUsers.Alice.Id}}","oldPrice":120,"newPrice":95,"currency":"EUR","changedAt":"2026-12-19T10:00:00Z"}""";

        await Broker.PublishAsync(ItemPriceChanged.RoutingKey, legacy, Guid.CreateVersion7().ToString());

        Assert.True(await Eventually.TrueAsync(async () => (await NotificationsOfAsync(TestUsers.Claire)).TotalCount == 1));
    }

    [Fact]
    public async Task Notifications_account_cannot_publish_events()
    {
        await using var connection = await Broker.ConnectAsync(RabbitMqTestBroker.Notifications);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));

        await Assert.ThrowsAnyAsync<OperationInterruptedException>(async () =>
            await channel.BasicPublishAsync(CatalogEvents.Exchange, ItemPriceChanged.RoutingKey, mandatory: true,
                new BasicProperties(), Encoding.UTF8.GetBytes("{}")));
    }
}
