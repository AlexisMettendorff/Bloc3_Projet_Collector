using System.Net;
using System.Text.Json;
using Collector.AcceptanceTests.Support;
using Collector.Contracts.Events;
using Collector.Testing;
using Microsoft.EntityFrameworkCore;
using Reqnroll;

namespace Collector.AcceptanceTests.Steps;

// US-05 — Suivre un article ; US-06 — Être notifié d'un changement de prix.
// Parcours réel : Catalog (HTTP) -> outbox -> RabbitMQ -> consommateur Notifications -> API Notifications (HTTP).
[Binding]
public sealed class NotificationSteps(CatalogDriver driver)
{
    private string SubscriptionUrl => $"/api/subscriptions/items/{driver.CurrentItemId}";

    private async Task FollowAsync(TestUser? user)
    {
        var response = await driver.SendToNotificationsAsync(HttpMethod.Put, SubscriptionUrl, user);
        if (user is not null && user.Roles.Contains("buyer"))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
    }

    private async Task<List<Guid>> FollowedItemsAsync(string buyer)
    {
        var response = await driver.SendToNotificationsAsync(HttpMethod.Get, "/api/me/subscriptions", TestUsers.ByName(buyer));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. response.Json.EnumerateArray().Select(s => s.GetProperty("itemId").GetGuid())];
    }

    private async Task<List<JsonElement>> NotificationsOfAsync(string buyer)
    {
        var response = await driver.SendToNotificationsAsync(HttpMethod.Get, "/api/me/notifications", TestUsers.ByName(buyer));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. response.Json.GetProperty("items").EnumerateArray()];
    }

    [When(@"^""(.*)"" suit l'article$")]
    public Task WhenTheUserFollowsTheItem(string user) => FollowAsync(TestUsers.ByName(user));

    [When(@"^il suit l'article$")]
    public Task WhenTheCurrentUserFollowsTheItem() => FollowAsync(driver.CurrentUser);

    [Given(@"^l'article est suivi par ""([^""]*)""$")]
    public Task GivenTheItemIsFollowedBy(string buyer) => FollowAsync(TestUsers.ByName(buyer));

    [Given(@"^l'article est suivi par ""([^""]*)"" et ""([^""]*)""$")]
    public async Task GivenTheItemIsFollowedByTwoBuyers(string first, string second)
    {
        await FollowAsync(TestUsers.ByName(first));
        await FollowAsync(TestUsers.ByName(second));
    }

    [When(@"^""(.*)"" ne suit plus l'article$")]
    public async Task WhenTheBuyerUnfollows(string buyer)
    {
        var response = await driver.SendToNotificationsAsync(HttpMethod.Delete, SubscriptionUrl, TestUsers.ByName(buyer));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Then(@"^l'article figure dans la liste des articles suivis par ""(.*)""$")]
    public async Task ThenTheItemIsFollowed(string buyer) =>
        Assert.Contains(driver.CurrentItemId!.Value, await FollowedItemsAsync(buyer));

    [Then(@"^l'article ne figure pas dans la liste des articles suivis par ""(.*)""$")]
    public async Task ThenTheItemIsNotFollowed(string buyer) =>
        Assert.DoesNotContain(driver.CurrentItemId!.Value, await FollowedItemsAsync(buyer));

    [Given(@"^""(.*)"" a modifié le prix à (.+) €$")]
    public async Task GivenTheSellerChangedThePrice(string seller, string price)
    {
        var response = await driver.ChangePriceAsync(TestUsers.ByName(seller), CatalogDriver.ParseAmount(price));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Then(@"^""([^""]*)"" reçoit une notification indiquant le passage de (.+) € à (.+) €$")]
    public Task ThenTheBuyerIsNotified(string buyer, string oldPrice, string newPrice) =>
        AssertNotifiedAsync(buyer, CatalogDriver.ParseAmount(oldPrice), CatalogDriver.ParseAmount(newPrice));

    [Then(@"^""([^""]*)"" et ""([^""]*)"" reçoivent une notification indiquant le passage de (.+) € à (.+) €$")]
    public async Task ThenBothBuyersAreNotified(string first, string second, string oldPrice, string newPrice)
    {
        await AssertNotifiedAsync(first, CatalogDriver.ParseAmount(oldPrice), CatalogDriver.ParseAmount(newPrice));
        await AssertNotifiedAsync(second, CatalogDriver.ParseAmount(oldPrice), CatalogDriver.ParseAmount(newPrice));
    }

    private async Task AssertNotifiedAsync(string buyer, decimal oldPrice, decimal newPrice)
    {
        Assert.True(await Eventually.TrueAsync(async () => (await NotificationsOfAsync(buyer)).Count > 0),
            $"Aucune notification reçue par {buyer}");
        var notification = Assert.Single(await NotificationsOfAsync(buyer));
        Assert.Equal((driver.CurrentItemId, oldPrice, newPrice),
            ((Guid?)notification.GetProperty("itemId").GetGuid(),
             notification.GetProperty("oldPrice").GetDecimal(),
             notification.GetProperty("newPrice").GetDecimal()));
    }

    [Then(@"^""(.*)"" ne reçoit aucune notification$")]
    public async Task ThenTheBuyerIsNotNotified(string buyer)
    {
        // Les abonnés ont été notifiés : l'événement a donc été entièrement traité
        await WaitUntilProcessedAsync();
        Assert.Empty(await NotificationsOfAsync(buyer));
    }

    [When(@"^le même événement est reçu une seconde fois$")]
    public static async Task WhenTheSameEventIsDeliveredAgain()
    {
        await WaitUntilProcessedAsync();

        // Simule une seconde livraison (ex. arrêt du publieur entre la confirmation du broker et le COMMIT) :
        // même MessageId, même contenu, publié avec le compte du service Catalog
        var message = await Hooks.Catalog.WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync());
        await Hooks.Broker.PublishAsync(message.RoutingKey, message.Payload, message.Id.ToString(), message.Type);

        Assert.True(await Eventually.TrueAsync(async () =>
            await Hooks.Broker.MessageCountAsync(RabbitMqTestBroker.NotificationsQueue) == 0));
        // Laisse au consommateur le temps d'acquitter la seconde livraison
        await Task.Delay(TimeSpan.FromSeconds(1));
    }

    [Then(@"^""(.*)"" n'a reçu qu'une seule notification$")]
    public async Task ThenTheBuyerHasASingleNotification(string buyer) =>
        Assert.Single(await NotificationsOfAsync(buyer));

    private static async Task WaitUntilProcessedAsync() =>
        Assert.True(await Eventually.TrueAsync(async () =>
            await Hooks.Notifications.WithDbAsync(db => db.ProcessedMessages.AnyAsync())),
            $"L'événement {nameof(ItemPriceChanged)} n'a pas été traité par le service Notifications");
}
