using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.Api.Features.Items;

public sealed record CreateItemRequest(
    string? Title,
    string? Description,
    decimal? Price,
    decimal? ShippingCost,
    string? CategorySlug,
    IReadOnlyList<string>? PhotoUrls);

public sealed record ChangePriceRequest(decimal? NewPrice);

/// <summary>Vue publique d'un article dans une liste. Ne contient aucune donnée personnelle du vendeur (RG-12).</summary>
public sealed record ItemSummary(
    Guid Id,
    string Title,
    decimal Price,
    decimal ShippingCost,
    string Currency,
    string CategorySlug,
    string SellerPseudonym,
    string? MainPhotoUrl,
    DateTimeOffset? PublishedAt);

/// <summary>
/// Détail d'un article. Les champs propres au vendeur (statut, motif de refus, montant net)
/// ne sont renseignés que pour le vendeur propriétaire.
/// </summary>
public sealed record ItemDetails(
    Guid Id,
    string Title,
    string Description,
    decimal Price,
    decimal ShippingCost,
    string Currency,
    string CategorySlug,
    string SellerPseudonym,
    IReadOnlyList<string> PhotoUrls,
    DateTimeOffset? PublishedAt,
    ItemStatus? Status,
    string? RejectionReason,
    decimal? SellerNetAmount)
{
    public static ItemDetails From(Item item, bool forOwner) => new(
        item.Id,
        item.Title,
        item.Description,
        item.Price,
        item.ShippingCost,
        item.Currency,
        item.Category?.Slug ?? string.Empty,
        item.SellerPseudonym,
        item.PhotoUrls,
        item.PublishedAt,
        forOwner ? item.Status : null,
        forOwner ? item.RejectionReason : null,
        forOwner ? item.SellerNetAmount : null);
}

public sealed record PriceChangeView(decimal OldPrice, decimal NewPrice, DateTimeOffset ChangedAt);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
