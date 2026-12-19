using Collector.Catalog.Api.Features.Items;

namespace Collector.Catalog.Testing;

/// <summary>Jeux de données de test pour la création d'articles.</summary>
public static class ItemRequests
{
    public static CreateItemRequest Valid(
        decimal price = 120.00m,
        decimal shippingCost = 8.50m,
        string categorySlug = "figurines",
        string title = "Figurine Boba Fett 1979",
        string description = "Figurine originale de 1979, en très bon état, avec sa boîte d'origine et sa notice.") =>
        new(title, description, price, shippingCost, categorySlug, ["https://images.collector.test/boba-fett-1.jpg"]);
}
