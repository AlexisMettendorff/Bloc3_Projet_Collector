namespace Collector.Contracts.Events;

/// <summary>
/// Événement publié par le service Catalog lorsqu'un vendeur modifie le prix d'un article.
/// Consommateurs : service Notifications (acheteurs qui suivent l'article) et composant anti-fraude.
/// </summary>
/// <remarks>
/// Transfert d'état porté par l'événement : le titre est inclus pour que les consommateurs n'aient pas
/// à rappeler le service Catalog. Évolutions de schéma : ajouts de champs uniquement (compatibilité ascendante).
/// </remarks>
/// <param name="ItemId">Identifiant de l'article.</param>
/// <param name="SellerId">Identifiant du vendeur (sujet OIDC émis par Keycloak).</param>
/// <param name="Title">Titre de l'article au moment du changement.</param>
/// <param name="OldPrice">Prix avant modification.</param>
/// <param name="NewPrice">Prix après modification.</param>
/// <param name="Currency">Devise (ISO 4217).</param>
/// <param name="ChangedAt">Date de la modification.</param>
public sealed record ItemPriceChanged(
    Guid ItemId,
    string SellerId,
    string Title,
    decimal OldPrice,
    decimal NewPrice,
    string Currency,
    DateTimeOffset ChangedAt)
{
    /// <summary>Clé de routage AMQP sur l'exchange <see cref="CatalogEvents.Exchange"/>.</summary>
    public const string RoutingKey = "item.price-changed";
}
