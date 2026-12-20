using Collector.Contracts.Events;

namespace Collector.Catalog.Api.Domain;

/// <summary>Article mis en vente par un vendeur particulier.</summary>
public sealed class Item
{
    private readonly List<PriceChange> _priceHistory = [];

    public Guid Id { get; private set; }

    /// <summary>Identifiant du vendeur (claim "sub" du jeton OIDC). Jamais exposé publiquement (RG-12).</summary>
    public string SellerId { get; private set; } = string.Empty;

    /// <summary>Pseudonyme affiché publiquement à la place de l'identité du vendeur (RG-12).</summary>
    public string SellerPseudonym { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }
    public Category? Category { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public decimal Price { get; private set; }
    public decimal ShippingCost { get; private set; }
    public string Currency { get; private set; } = ItemRules.Currency;
    public List<string> PhotoUrls { get; private set; } = [];
    public ItemStatus Status { get; private set; }
    public string? RejectionReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>Jeton de concurrence optimiste (colonne système xmin de PostgreSQL).</summary>
    public uint Version { get; private set; }

    public IReadOnlyList<PriceChange> PriceHistory => _priceHistory;

    public decimal SellerNetAmount => Commission.SellerNetAmount(Price);

    private Item()
    {
    }

    /// <summary>
    /// Soumission d'un article par un vendeur (US-02) suivie du contrôle automatique (US-03).
    /// Les données doivent avoir été validées au préalable (RG-01 à RG-06).
    /// </summary>
    public static Item Submit(
        string sellerId,
        string sellerPseudonym,
        Category category,
        string title,
        string description,
        decimal price,
        decimal shippingCost,
        IEnumerable<string> photoUrls,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sellerId);
        ArgumentNullException.ThrowIfNull(category);
        if (!ItemRules.IsValidPrice(price))
        {
            throw new ArgumentOutOfRangeException(nameof(price));
        }

        var item = new Item
        {
            Id = Guid.CreateVersion7(now),
            SellerId = sellerId,
            SellerPseudonym = sellerPseudonym,
            CategoryId = category.Id,
            Category = category,
            Title = title.Trim(),
            Description = description.Trim(),
            Price = price,
            ShippingCost = shippingCost,
            PhotoUrls = [.. photoUrls],
            Status = ItemStatus.PendingReview,
            CreatedAt = now,
            UpdatedAt = now,
        };

        item.ApplyAutomatedControl(category, now);
        return item;
    }

    /// <summary>
    /// Contrôle automatique (US-03) : RG-07 (coordonnées) puis RG-08 (prix plafond).
    /// Une coordonnée en clair est refusée ; une coordonnée masquée (heuristique) part en revue manuelle.
    /// </summary>
    private void ApplyAutomatedControl(Category category, DateTimeOffset now)
    {
        var contactRisk = (ContactInfoRisk)Math.Max(
            (int)ContactInfoDetector.Assess(Title), (int)ContactInfoDetector.Assess(Description));

        if (contactRisk == ContactInfoRisk.Explicit)
        {
            Status = ItemStatus.Rejected;
            RejectionReason = ItemRules.RejectionContactInfo;
            return;
        }

        if (contactRisk == ContactInfoRisk.Suspected || category.RequiresManualReview(Price))
        {
            Status = ItemStatus.ManualReview;
            return;
        }

        Status = ItemStatus.Published;
        PublishedAt = now;
    }

    public bool IsOwnedBy(string? userId) => userId is not null && string.Equals(SellerId, userId, StringComparison.Ordinal);

    /// <summary>
    /// Modification du prix par le vendeur (US-04, RG-10, RG-11).
    /// Une hausse au-delà du plafond de la catégorie renvoie l'article en revue manuelle (RG-08),
    /// pour empêcher de contourner le contrôle en publiant d'abord à un prix bas.
    /// </summary>
    public PriceChangeResult ChangePrice(decimal newPrice, Category category, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(category);

        if (Status is not (ItemStatus.Published or ItemStatus.ManualReview))
        {
            return PriceChangeResult.NotApplied(PriceChangeOutcome.InvalidStatus);
        }

        if (!ItemRules.IsValidPrice(newPrice))
        {
            return PriceChangeResult.NotApplied(PriceChangeOutcome.InvalidPrice);
        }

        if (newPrice == Price)
        {
            return PriceChangeResult.NotApplied(PriceChangeOutcome.Unchanged);
        }

        var oldPrice = Price;
        Price = newPrice;
        UpdatedAt = now;
        _priceHistory.Add(new PriceChange(Id, oldPrice, newPrice, now));

        if (Status == ItemStatus.Published && category.RequiresManualReview(newPrice))
        {
            Status = ItemStatus.ManualReview;
        }

        return PriceChangeResult.Success(new ItemPriceChanged(Id, SellerId, Title, oldPrice, newPrice, Currency, now));
    }
}

public enum PriceChangeOutcome
{
    Changed,
    Unchanged,
    InvalidPrice,
    InvalidStatus,
}

public sealed record PriceChangeResult(PriceChangeOutcome Outcome, ItemPriceChanged? Event)
{
    public static PriceChangeResult Success(ItemPriceChanged @event) => new(PriceChangeOutcome.Changed, @event);

    public static PriceChangeResult NotApplied(PriceChangeOutcome outcome) => new(outcome, null);
}
