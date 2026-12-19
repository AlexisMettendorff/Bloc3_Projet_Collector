using System.Net;
using System.Text.Json;
using Collector.Catalog.AcceptanceTests.Support;
using Collector.Catalog.Testing;
using Collector.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Reqnroll;

namespace Collector.Catalog.AcceptanceTests.Steps;

// US-04 — Modifier le prix d'un article
[Binding]
public sealed class PriceSteps(CatalogDriver driver)
{
    [Given(@"^un article publié au prix de (.+) € appartenant au vendeur ""(.*)""$")]
    public async Task GivenAPublishedItem(string price, string seller)
    {
        var response = await driver.SubmitItemAsync(TestUsers.ByName(seller), ItemRequests.Valid(price: CatalogDriver.ParseAmount(price)));
        Assert.Equal("Published", response.Json.GetProperty("status").GetString());
    }

    [Given(@"^un article ""Refusé"" appartenant au vendeur ""(.*)""$")]
    public async Task GivenARejectedItem(string seller)
    {
        var response = await driver.SubmitItemAsync(TestUsers.ByName(seller), ItemRequests.Valid(
            description: "Figurine en très bon état, écrivez-moi sur jean@mail.fr pour en discuter."));
        Assert.Equal("Rejected", response.Json.GetProperty("status").GetString());
    }

    [When(@"^""(.*)"" modifie le prix à (.+) €$")]
    public Task WhenTheSellerChangesThePriceTo(string seller, string price) =>
        driver.ChangePriceAsync(TestUsers.ByName(seller), CatalogDriver.ParseAmount(price));

    [When(@"^""(.*)"" modifie le prix$")]
    public Task WhenTheSellerChangesThePrice(string seller) => driver.ChangePriceAsync(TestUsers.ByName(seller), 95m);

    [When(@"^le vendeur ""(.*)"" modifie le prix de cet article$")]
    public Task WhenAnotherSellerChangesThePrice(string seller) => driver.ChangePriceAsync(TestUsers.ByName(seller), 1m);

    [Then(@"^le prix de l'article est de (.+) €$")]
    public async Task ThenThePriceIs(string price)
    {
        Assert.Equal(HttpStatusCode.OK, driver.LastResponse!.StatusCode);
        var item = await driver.GetCurrentItemAsOwnerAsync();
        Assert.Equal(CatalogDriver.ParseAmount(price), item.GetProperty("price").GetDecimal());
    }

    [Then(@"^le prix de l'article est inchangé$")]
    public async Task ThenThePriceIsUnchanged()
    {
        var item = await driver.GetCurrentItemAsOwnerAsync();
        Assert.Equal(driver.InitialPrice, item.GetProperty("price").GetDecimal());
    }

    [Then(@"^l'historique des prix contient le passage de (.+) € à (.+) €$")]
    public async Task ThenThePriceHistoryContains(string oldPrice, string newPrice)
    {
        var response = await driver.SendAsync(HttpMethod.Get, $"/api/items/{driver.CurrentItemId}/price-history", driver.ItemOwner);
        var entries = response.Json.EnumerateArray()
            .Select(e => (e.GetProperty("oldPrice").GetDecimal(), e.GetProperty("newPrice").GetDecimal()));
        Assert.Contains((CatalogDriver.ParseAmount(oldPrice), CatalogDriver.ParseAmount(newPrice)), entries);
    }

    // L'événement est écrit dans l'outbox, dans la même transaction que le prix ; il est ensuite publié sur RabbitMQ
    [Then(@"^un événement ""(.*)"" est émis avec l'ancien et le nouveau prix$")]
    public async Task ThenAnEventIsEmitted(string eventType)
    {
        var messages = await Hooks.Api.WithDbAsync(db => db.OutboxMessages.AsNoTracking().ToListAsync());
        var message = Assert.Single(messages);
        Assert.Equal(eventType, message.Type);
        var @event = JsonSerializer.Deserialize<ItemPriceChanged>(message.Payload, JsonSerializerOptions.Web)!;
        Assert.Equal((driver.CurrentItemId, driver.InitialPrice, driver.LastRequestedPrice),
            ((Guid?)@event.ItemId, (decimal?)@event.OldPrice, (decimal?)@event.NewPrice));
    }

    [Then(@"^aucun événement n'est émis$")]
    public static async Task ThenNoEventIsEmitted() =>
        Assert.Equal(0, await Hooks.Api.WithDbAsync(db => db.OutboxMessages.CountAsync()));
}
