namespace Collector.Notifications.Api.Domain;

/// <summary>Un acheteur suit un article (US-05). Clé : (acheteur, article).</summary>
/// <remarks>
/// Créé par un <c>INSERT … ON CONFLICT DO NOTHING</c> (voir NotificationEndpoints.Follow) :
/// suivre deux fois le même article, y compris par deux requêtes simultanées, reste sans erreur.
/// </remarks>
public sealed class Subscription
{
    /// <summary>Identifiant de l'acheteur (claim "sub" du jeton Keycloak).</summary>
    public string BuyerId { get; private set; } = string.Empty;

    public Guid ItemId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private Subscription()
    {
    }
}
