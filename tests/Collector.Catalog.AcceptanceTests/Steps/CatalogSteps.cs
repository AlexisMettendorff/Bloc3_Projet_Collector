using System.Net;
using Collector.Catalog.AcceptanceTests.Support;
using Collector.Catalog.Testing;
using Reqnroll;

namespace Collector.Catalog.AcceptanceTests.Steps;

// US-01 — Consulter le catalogue sans compte
[Binding]
public sealed class CatalogSteps(CatalogDriver driver)
{
    private ApiResponse? _catalog;

    [Given(@"^des articles publiés dans le catalogue$")]
    public async Task GivenPublishedItems()
    {
        for (var i = 1; i <= 3; i++)
        {
            await driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(title: $"Figurine de collection n°{i}"));
        }
    }

    [Given(@"^un article ""Publié"" et un article ""En revue manuelle""$")]
    public async Task GivenAPublishedAndAManualReviewItem()
    {
        await driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(price: 150m, categorySlug: "posters"));
        await driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(price: 15_000m, categorySlug: "posters"));
    }

    [Given(@"^des articles publiés dans les catégories ""(.*)"" et ""(.*)""$")]
    public async Task GivenItemsInCategories(string first, string second)
    {
        await driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(categorySlug: first, title: "Article de la première catégorie"));
        await driver.SubmitItemAsync(TestUsers.Alice, ItemRequests.Valid(categorySlug: second, title: "Article de la seconde catégorie"));
        await driver.SubmitItemAsync(TestUsers.Bob, ItemRequests.Valid(categorySlug: second, title: "Autre article de la seconde"));
    }

    [Given(@"^un article publié par le vendeur ""(.*)""$")]
    public async Task GivenAnItemPublishedBy(string seller) =>
        Assert.Equal(HttpStatusCode.Created,
            (await driver.SubmitItemAsync(TestUsers.ByName(seller), ItemRequests.Valid())).StatusCode);

    [When(@"^un visiteur non authentifié consulte le catalogue$")]
    public async Task WhenAnAnonymousVisitorBrowsesTheCatalog() =>
        _catalog = await driver.SendAsync(HttpMethod.Get, "/api/items", user: null);

    [When(@"^un visiteur filtre le catalogue sur la catégorie ""(.*)""$")]
    public async Task WhenAVisitorFiltersByCategory(string category) =>
        _catalog = await driver.SendAsync(HttpMethod.Get, $"/api/items?category={category}", user: null);

    [When(@"^un visiteur consulte le détail de cet article$")]
    public async Task WhenAVisitorViewsTheItem() =>
        await driver.SendAsync(HttpMethod.Get, $"/api/items/{driver.CurrentItemId}", user: null);

    [Then(@"^il obtient la liste des articles publiés$")]
    public void ThenTheyGetThePublishedItems()
    {
        Assert.Equal(HttpStatusCode.OK, _catalog!.StatusCode);
        var ids = _catalog.Json.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid());
        Assert.Equal(driver.PublishedItems.Order(), ids.Order());
    }

    [Then(@"^la réponse est paginée$")]
    public void ThenTheResponseIsPaginated()
    {
        var json = _catalog!.Json;
        Assert.Equal(1, json.GetProperty("page").GetInt32());
        Assert.True(json.GetProperty("pageSize").GetInt32() > 0);
        Assert.Equal(driver.PublishedItems.Count, json.GetProperty("totalCount").GetInt32());
    }

    [Then(@"^seul l'article ""Publié"" apparaît$")]
    public void ThenOnlyThePublishedItemIsListed()
    {
        var ids = _catalog!.Json.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(driver.PublishedItems, ids);
    }

    [Then(@"^seuls les articles de la catégorie ""(.*)"" apparaissent$")]
    public void ThenOnlyItemsOfCategoryAreListed(string category)
    {
        var items = _catalog!.Json.GetProperty("items").EnumerateArray().ToList();
        Assert.All(items, i => Assert.Equal(category, i.GetProperty("categorySlug").GetString()));
        Assert.Equal(driver.ItemsByCategory[category].Order(), items.Select(i => i.GetProperty("id").GetGuid()).Order());
    }

    [Then(@"^il voit le pseudonyme du vendeur ""(.*)""$")]
    public void ThenTheySeeTheSellerPseudonym(string pseudonym)
    {
        Assert.Equal(HttpStatusCode.OK, driver.LastResponse!.StatusCode);
        Assert.Equal(pseudonym, driver.LastResponse.Json.GetProperty("sellerPseudonym").GetString());
    }

    [Then(@"^la réponse ne contient ni l'email ni l'identifiant interne du vendeur$")]
    public void ThenTheResponseContainsNoPersonalData()
    {
        var body = driver.LastResponse!.Body;
        Assert.DoesNotContain(driver.ItemOwner!.Id, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@", body, StringComparison.Ordinal);
        Assert.False(driver.LastResponse.Json.TryGetProperty("sellerId", out _));
    }
}
