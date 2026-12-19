using Collector.Catalog.Testing;
using Reqnroll;

// Les scénarios partagent une même base : exécution séquentielle
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Collector.Catalog.AcceptanceTests.Support;

[Binding]
public sealed class Hooks
{
    public static CatalogApiFactory Api { get; private set; } = null!;

    [BeforeTestRun]
    public static async Task StartApiAsync()
    {
        Api = new CatalogApiFactory();
        await Api.StartAsync();
    }

    [AfterTestRun]
    public static async Task StopApiAsync() => await Api.DisposeAsync();

    [BeforeScenario]
    public static Task ResetDatabaseAsync() => Api.ResetDatabaseAsync();
}
