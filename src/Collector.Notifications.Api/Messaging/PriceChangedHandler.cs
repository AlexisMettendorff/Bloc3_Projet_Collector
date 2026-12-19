using Collector.Contracts.Events;
using Collector.Notifications.Api.Domain;
using Collector.Notifications.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Collector.Notifications.Api.Messaging;

public enum HandleOutcome
{
    Processed,
    Duplicate,
}

public sealed record HandleResult(HandleOutcome Outcome, int NotificationsCreated);

/// <summary>
/// Traitement d'un événement <see cref="ItemPriceChanged"/> : une notification par acheteur qui suit l'article (US-06).
/// </summary>
/// <remarks>
/// Idempotent : le <c>MessageId</c> est enregistré dans <c>processed_messages</c> dans la même transaction
/// que les notifications. Un message livré deux fois (livraison « au moins une fois ») ne produit rien la
/// seconde fois, y compris si les deux livraisons sont traitées en parallèle par deux réplicas
/// (la clé primaire sérialise les insertions concurrentes).
/// </remarks>
public sealed partial class PriceChangedHandler(
    NotificationsDbContext db, TimeProvider clock, NotificationsTelemetry telemetry, ILogger<PriceChangedHandler> logger)
{
    public const string ConsumerName = "notifications.item-price-changed";

    public async Task<HandleResult> HandleAsync(Guid messageId, ItemPriceChanged @event, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var now = clock.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var firstDelivery = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO processed_messages (message_id, consumer, processed_at)
            VALUES ({messageId}, {ConsumerName}, {now})
            ON CONFLICT DO NOTHING
            """,
            ct) == 1;

        if (!firstDelivery)
        {
            await transaction.RollbackAsync(ct);
            telemetry.MessageConsumed("duplicate");
            LogDuplicate(messageId);
            return new HandleResult(HandleOutcome.Duplicate, 0);
        }

        var subscribers = await db.Subscriptions
            .Where(s => s.ItemId == @event.ItemId && s.BuyerId != @event.SellerId)
            .Select(s => s.BuyerId)
            .ToListAsync(ct);

        foreach (var buyerId in subscribers)
        {
            db.Notifications.Add(Notification.ForPriceChange(buyerId, @event, messageId, now));
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        telemetry.MessageConsumed("processed");
        telemetry.NotificationsCreated(subscribers.Count);
        LogProcessed(messageId, @event.ItemId, subscribers.Count);
        return new HandleResult(HandleOutcome.Processed, subscribers.Count);
    }

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information,
        Message = "Changement de prix {MessageId} de l'article {ItemId} : {Count} notification(s) créée(s)")]
    private partial void LogProcessed(Guid messageId, Guid itemId, int count);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Information, Message = "Message {MessageId} déjà traité : ignoré")]
    private partial void LogDuplicate(Guid messageId);
}
