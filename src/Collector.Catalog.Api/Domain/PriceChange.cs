namespace Collector.Catalog.Api.Domain;

/// <summary>Historique des prix d'un article (RG-11).</summary>
public sealed class PriceChange
{
    public Guid Id { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal OldPrice { get; private set; }
    public decimal NewPrice { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }

    private PriceChange()
    {
    }

    internal PriceChange(Guid itemId, decimal oldPrice, decimal newPrice, DateTimeOffset changedAt)
    {
        Id = Guid.CreateVersion7(changedAt);
        ItemId = itemId;
        OldPrice = oldPrice;
        NewPrice = newPrice;
        ChangedAt = changedAt;
    }
}
