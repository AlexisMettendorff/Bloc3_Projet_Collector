using Collector.Testing;
using Reqnroll;

// Les scénarios partagent les mêmes bases et le même broker : exécution séquentielle
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Collector.AcceptanceTests.Support;

/// <summary>
/// Environnement de bout en bout démarré une fois pour toute la campagne : RabbitMQ (topologie de développement),
/// service Catalog (compte AMQP <c>catalog</c>) et service Notifications (compte <c>notifications</c>),
/// chacun avec sa propre base PostgreSQL.
/// </summary>
[Binding]
public sealed class Hooks
{
    public static RabbitMqTestBroker Broker { get; private set; } = null!;
    public static CatalogApiFactory Catalog { get; private set; } = null!;
    public static NotificationsApiFactory Notifications { get; private set; } = null!;

    [BeforeTestRun]
    public static async Task StartEnvironmentAsync()
    {
        Broker = new RabbitMqTestBroker();
        await Broker.StartAsync();
        Catalog = new CatalogApiFactory(Broker.UriFor(RabbitMqTestBroker.Catalog));
        Notifications = new NotificationsApiFactory(Broker.UriFor(RabbitMqTestBroker.Notifications));
        await Task.WhenAll(Catalog.StartAsync(), Notifications.StartAsync());
    }

    [AfterTestRun]
    public static async Task StopEnvironmentAsync()
    {
        await Catalog.DisposeAsync();
        await Notifications.DisposeAsync();
        await Broker.DisposeAsync();
    }

    [BeforeScenario]
    public static async Task ResetAsync()
    {
        await Catalog.ResetDatabaseAsync();
        await Notifications.ResetDatabaseAsync();
        await Broker.PurgeAllAsync();
    }
}
