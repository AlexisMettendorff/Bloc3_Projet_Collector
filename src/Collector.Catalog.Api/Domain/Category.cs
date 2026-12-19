namespace Collector.Catalog.Api.Domain;

/// <summary>
/// Catégorie du catalogue. Créée uniquement par un administrateur (EF-04).
/// </summary>
public sealed class Category
{
    public Guid Id { get; private set; }

    /// <summary>Identifiant lisible utilisé dans les URL et les filtres (ex. "figurines").</summary>
    public string Slug { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>
    /// Prix au-delà duquel un article part en revue manuelle (RG-08) :
    /// le segment de Collector exclut le luxe, un prix très élevé est suspect.
    /// </summary>
    public decimal ReviewPriceCeiling { get; private set; }

    private Category()
    {
    }

    public Category(Guid id, string slug, string name, decimal reviewPriceCeiling)
    {
        Id = id;
        Slug = slug;
        Name = name;
        ReviewPriceCeiling = reviewPriceCeiling;
    }

    public bool RequiresManualReview(decimal price) => price > ReviewPriceCeiling;
}
