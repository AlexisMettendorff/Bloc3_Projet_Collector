using System.Net;
using Collector.Catalog.AcceptanceTests.Support;
using Collector.Catalog.Api.Features.Items;
using Collector.Catalog.Api.Infrastructure;
using Collector.Catalog.Testing;
using Microsoft.EntityFrameworkCore;
using Reqnroll;

namespace Collector.Catalog.AcceptanceTests.Steps;

// US-02 — Mettre un article en vente ; US-03 — Contrôle automatique
[Binding]
public sealed class SellingSteps(CatalogDriver driver)
{
    private static readonly Dictionary<string, string> JsonFields = new()
    {
        ["titre"] = "title",
        ["description"] = "description",
        ["prix"] = "price",
        ["frais de port"] = "shippingCost",
        ["photos"] = "photoUrls",
        ["catégorie"] = "categorySlug",
    };

    [When(@"^il soumet un article valide au prix de (.+) € avec (.+) € de frais de port$")]
    public Task WhenTheySubmitAValidItem(string price, string shipping) =>
        driver.SubmitItemAsync(driver.CurrentUser, ItemRequests.Valid(
            price: CatalogDriver.ParseAmount(price), shippingCost: CatalogDriver.ParseAmount(shipping)));

    [When(@"^il soumet un article$")]
    public Task WhenTheySubmitAnItem() => driver.SubmitItemAsync(driver.CurrentUser, ItemRequests.Valid());

    [When(@"^il soumet un article dont (.+) vaut (.+)$")]
    public Task WhenTheySubmitAnItemWith(string field, string value)
    {
        var text = value.Trim('"');
        var request = ItemRequests.Valid();
        request = field switch
        {
            "titre" => request with { Title = text },
            "description" => request with { Description = text },
            "prix" => request with { Price = CatalogDriver.ParseAmount(text) },
            "frais de port" => request with { ShippingCost = CatalogDriver.ParseAmount(text) },
            "photos" when text == "aucune" => request with { PhotoUrls = [] },
            "catégorie" => request with { CategorySlug = text },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Champ inconnu"),
        };
        return driver.SubmitItemAsync(driver.CurrentUser, request);
    }

    [When(@"^un vendeur soumet un article conforme$")]
    public Task WhenASellerSubmitsACompliantItem() => driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid());

    [When(@"^un vendeur soumet un article dont la description contient ""(.*)""$")]
    public Task WhenASellerSubmitsAnItemWhoseDescriptionContains(string text) =>
        driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(
            description: $"Figurine originale en très bon état, boîte d'origine. {text}"));

    [When(@"^un vendeur soumet un poster au prix de (.+) €$")]
    public Task WhenASellerSubmitsAPoster(string price) =>
        driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(
            price: CatalogDriver.ParseAmount(price), categorySlug: "posters", title: "Poster Star Wars dédicacé"));

    [Given(@"^la catégorie ""(.*)"" avec un prix plafond de (.+) €$")]
    public static async Task GivenTheCategoryCeiling(string slug, string ceiling)
    {
        var actual = await Hooks.Api.WithDbAsync(db =>
            db.Categories.Where(c => c.Slug == slug).Select(c => c.ReviewPriceCeiling).SingleAsync());
        Assert.Equal(CatalogDriver.ParseAmount(ceiling), actual);
    }

    [Then(@"^l'article est créé$")]
    public void ThenTheItemIsCreated() => Assert.Equal(HttpStatusCode.Created, driver.LastResponse!.StatusCode);

    [Then(@"^le montant net vendeur affiché est de (.+) €$")]
    public void ThenTheSellerNetAmountIs(string amount) =>
        Assert.Equal(CatalogDriver.ParseAmount(amount), driver.LastResponse!.Json.GetProperty("sellerNetAmount").GetDecimal());

    [Then(@"^le message d'erreur concerne le champ (.+)$")]
    public void ThenTheErrorConcernsField(string field)
    {
        var errors = driver.LastResponse!.Json.GetProperty("errors");
        Assert.True(errors.TryGetProperty(JsonFields[field], out _), $"Erreur attendue sur '{JsonFields[field]}' : {errors}");
    }

    [Then(@"^le motif de refus indique ""(.*)""$")]
    public async Task ThenTheRejectionReasonIs(string reason)
    {
        var item = await driver.GetCurrentItemAsOwnerAsync();
        Assert.Equal(reason, item.GetProperty("rejectionReason").GetString());
    }
}
