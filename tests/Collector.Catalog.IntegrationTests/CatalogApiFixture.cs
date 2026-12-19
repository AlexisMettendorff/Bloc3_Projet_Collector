using Collector.Testing;

namespace Collector.Catalog.IntegrationTests;

/// <summary>
/// Une seule API et un seul conteneur PostgreSQL pour toute la collection de tests.
/// Publication de l'outbox désactivée : ces tests vérifient le contenu de l'outbox, pas son envoi
/// (voir <see cref="OutboxPublishingTests"/>).
/// </summary>
public sealed class CatalogApiFixture : IAsyncLifetime
{
    public CatalogApiFactory Factory { get; } = new();

    public Task InitializeAsync() => Factory.StartAsync();

    public async Task DisposeAsync() => await Factory.DisposeAsync();
}

[CollectionDefinition(Name)]
public sealed class CatalogApiTestGroup : ICollectionFixture<CatalogApiFixture>
{
    public const string Name = "Catalog API";
}

/// <summary>Classe de base : base de données remise à zéro avant chaque test.</summary>
[Collection(CatalogApiTestGroup.Name)]
public abstract class CatalogApiTestBase(CatalogApiFixture fixture) : IAsyncLifetime
{
    protected CatalogApiFactory Api { get; } = fixture.Factory;

    public Task InitializeAsync() => Api.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;
}
