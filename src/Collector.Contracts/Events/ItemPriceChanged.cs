namespace Collector.Contracts.Events;

/// <summary>
/// Événement publié par le service Catalog lorsqu'un vendeur modifie le prix d'un article.
/// Consommateurs : service Notifications (acheteurs intéressés) et composant anti-fraude.
/// </summary>
public sealed record ItemPriceChanged(
    Guid ItemId,
    Guid SellerId,
    decimal OldPrice,
    decimal NewPrice,
    string Currency,
    DateTimeOffset ChangedAt);
