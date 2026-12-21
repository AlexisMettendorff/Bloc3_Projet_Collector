using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Collector.Notifications.Api.Messaging;

/// <summary>Traces et métriques propres au service Notifications.</summary>
public sealed class NotificationsTelemetry
{
    public const string Name = "Collector.Notifications";

    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Counter<long> _messages;
    private readonly Counter<long> _notificationsCreated;

    public NotificationsTelemetry(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(Name);
        _messages = meter.CreateCounter<long>("collector.messages.consumed", "{message}",
            "Messages consommés, par résultat : processed, duplicate, rejected (dead-letter), failed (remis en file)");
        _notificationsCreated = meter.CreateCounter<long>("collector.notifications.created", "{notification}",
            "Notifications créées pour les acheteurs");
    }

    public void MessageConsumed(string outcome) =>
        _messages.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void NotificationsCreated(int count) => _notificationsCreated.Add(count);
}
