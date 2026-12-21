using Collector.Contracts.Events;

namespace Collector.Notifications.Api.Domain;

public enum NotificationType
{
    PriceChanged,
}

/// <summary>Notification affichée dans l'espace personnel de l'acheteur (US-06).</summary>
public sealed class Notification
{
    public Guid Id { get; private set; }

    /// <summary>Acheteur destinataire (claim "sub").</summary>
    public string RecipientId { get; private set; } = string.Empty;

    public NotificationType Type { get; private set; }

    public Guid ItemId { get; private set; }

    public string ItemTitle { get; private set; } = string.Empty;

    public decimal OldPrice { get; private set; }

    public decimal NewPrice { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Date de l'événement métier (changement de prix), distincte de la date de création.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Message AMQP à l'origine de la notification (traçabilité, idempotence).</summary>
    public Guid SourceMessageId { get; private set; }

    private Notification()
    {
    }

    public static Notification ForPriceChange(string recipientId, ItemPriceChanged @event, Guid sourceMessageId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(@event);
        return new Notification
        {
            Id = Guid.CreateVersion7(now),
            RecipientId = recipientId,
            Type = NotificationType.PriceChanged,
            ItemId = @event.ItemId,
            ItemTitle = @event.Title,
            OldPrice = @event.OldPrice,
            NewPrice = @event.NewPrice,
            Currency = @event.Currency,
            OccurredAt = @event.ChangedAt,
            CreatedAt = now,
            SourceMessageId = sourceMessageId,
        };
    }
}
