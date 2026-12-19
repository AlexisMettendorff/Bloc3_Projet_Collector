namespace Collector.Contracts.Events;

/// <summary>
/// Événement publié par le service Catalog lorsqu'un vendeur modifie le prix d'un article.
/// Consommateurs : service Notifications (acheteurs intéressés) et composant anti-fraude.
/// </summary>
/// <param name="ItemId">Identifiant de l'article.</param>
/// <param name="SellerId">Identifiant du vendeur (sujet OIDC émis par Keycloak).</param>
/// <param name="OldPrice">Prix avant modification.</param>
/// <param name="NewPrice">Prix après modification.</param>
/// <param name="Currency">Devise (ISO 4217).</param>
/// <param name="ChangedAt">Date de la modification.</param>
public sealed record ItemPriceChanged(
    Guid ItemId,
    string SellerId,
    decimal OldPrice,
    decimal NewPrice,
    string Currency,
    DateTimeOffset ChangedAt)
{
    /// <summary>Clé de routage AMQP sur l'exchange catalog.events.</summary>
    public const string RoutingKey = "item.price-changed";
}
