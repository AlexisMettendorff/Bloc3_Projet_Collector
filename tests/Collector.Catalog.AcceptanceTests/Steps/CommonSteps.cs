using Collector.Catalog.AcceptanceTests.Support;
using Collector.Catalog.Testing;
using Reqnroll;

namespace Collector.Catalog.AcceptanceTests.Steps;

[Binding]
public sealed class CommonSteps(CatalogDriver driver)
{
    [Given(@"^un utilisateur authentifié avec le rôle ""(.*)""$")]
    public void GivenAUserWithRole(string role) =>
        driver.CurrentUser = role == "seller" ? TestUsers.Alice : new TestUser(Guid.NewGuid().ToString(), $"user-{role}", role);

    [Given(@"^un utilisateur authentifié avec le seul rôle ""(.*)""$")]
    public void GivenAUserWithOnlyRole(string role) =>
        driver.CurrentUser = new TestUser(Guid.NewGuid().ToString(), $"user-{role}", role);

    [Given(@"^un visiteur non authentifié$")]
    public void GivenAnAnonymousVisitor() => driver.CurrentUser = null;

    [Then(@"^la requête est refusée avec le code (\d+)$")]
    public void ThenTheRequestIsRefusedWith(int statusCode) =>
        Assert.Equal(statusCode, (int)driver.LastResponse!.StatusCode);

    [Then(@"^l'article a le statut ""(.*)""$")]
    public async Task ThenTheItemHasStatus(string frenchStatus)
    {
        var item = await driver.GetCurrentItemAsOwnerAsync();
        Assert.Equal(CatalogDriver.StatusCodeOf(frenchStatus), item.GetProperty("status").GetString());
    }

    [Then(@"^il apparaît dans le catalogue public$")]
    public async Task ThenItIsInThePublicCatalog() =>
        Assert.Contains(driver.CurrentItemId!.Value, await driver.GetPublicCatalogIdsAsync());

    [Then(@"^il n'apparaît pas dans le catalogue public$")]
    public async Task ThenItIsNotInThePublicCatalog() =>
        Assert.DoesNotContain(driver.CurrentItemId!.Value, await driver.GetPublicCatalogIdsAsync());
}
