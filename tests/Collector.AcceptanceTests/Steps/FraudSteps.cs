using System.Text.Json;
using Collector.AcceptanceTests.Support;
using Collector.Contracts.Events;
using Collector.Testing;
using Reqnroll;

namespace Collector.AcceptanceTests.Steps;

// US-07 — Transmettre les changements de prix à l'anti-fraude.
// Le composant anti-fraude n'existe pas encore (interne ou acheté) : il est représenté par sa file
// et par son compte RabbitMQ, qui n'a le droit de lire que cette file.
[Binding]
public sealed class FraudSteps(CatalogDriver driver)
{
    private ReceivedMessage? _received;

    private bool IsAboutCurrentItem(ReceivedMessage message) =>
        JsonSerializer.Deserialize<ItemPriceChanged>(message.Body, JsonSerializerOptions.Web)?.ItemId == driver.CurrentItemId;

    [Given(@"^le composant anti-fraude est indisponible$")]
    public static async Task GivenTheFraudComponentIsDown() =>
        Assert.Equal(0u, await Hooks.Broker.ConsumerCountAsync(RabbitMqTestBroker.FraudQueue));

    [Then(@"^le composant anti-fraude reçoit l'événement sur sa propre file$")]
    public async Task ThenTheFraudComponentReceivesTheEvent()
    {
        _received = await Hooks.Broker.WaitForMessageAsync(
            RabbitMqTestBroker.FraudQueue, RabbitMqTestBroker.Fraud, IsAboutCurrentItem);
        Assert.NotNull(_received);
        Assert.Equal(nameof(ItemPriceChanged), _received.Type);
    }

    [Then(@"^l'événement contient l'article, le vendeur, l'ancien et le nouveau prix et la date$")]
    public void ThenTheEventContainsTheExpectedData()
    {
        var @event = JsonSerializer.Deserialize<ItemPriceChanged>(_received!.Body, JsonSerializerOptions.Web)!;
        Assert.Equal((driver.CurrentItemId, driver.ItemOwner!.Id, driver.InitialPrice, driver.LastRequestedPrice),
            ((Guid?)@event.ItemId, @event.SellerId, (decimal?)@event.OldPrice, (decimal?)@event.NewPrice));
        Assert.InRange(@event.ChangedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
    }

    [Then(@"^l'événement reste en attente dans la file de l'anti-fraude jusqu'à son retour$")]
    public async Task ThenTheEventWaitsInTheFraudQueue()
    {
        // Message durable stocké dans la file quorum, sans consommateur
        Assert.True(await Eventually.TrueAsync(async () =>
            await Hooks.Broker.MessageCountAsync(RabbitMqTestBroker.FraudQueue) > 0));

        // « Retour » du composant : il se connecte avec son compte et lit l'événement
        var received = await Hooks.Broker.WaitForMessageAsync(
            RabbitMqTestBroker.FraudQueue, RabbitMqTestBroker.Fraud, IsAboutCurrentItem);
        Assert.NotNull(received);
    }
}
