using System.Text.Json;
using Collector.ServiceDefaults.Observability;

namespace Collector.Catalog.Api.Infrastructure;

/// <summary>
/// Message en attente de publication sur le broker (pattern « transactional outbox »).
/// Écrit dans la même transaction que la modification métier : aucun événement ne peut être perdu
/// si le broker est indisponible au moment de la modification.
/// </summary>
public sealed class OutboxMessage
{
    /// <summary>Identifiant du message, réutilisé comme MessageId AMQP (idempotence côté consommateur).</summary>
    public Guid Id { get; private set; }

    /// <summary>Type de l'événement (ex. ItemPriceChanged).</summary>
    public string Type { get; private set; } = string.Empty;

    /// <summary>Clé de routage AMQP.</summary>
    public string RoutingKey { get; private set; } = string.Empty;

    /// <summary>Contenu JSON de l'événement (colonne jsonb).</summary>
    public string Payload { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public int Attempts { get; private set; }

    /// <summary>
    /// Contexte de trace W3C de la requête d'origine : la publication, différée, est rattachée à la même trace
    /// (requête HTTP → outbox → RabbitMQ → consommateurs), visible de bout en bout dans Jaeger.
    /// </summary>
    public string? TraceParent { get; private set; }

    private OutboxMessage()
    {
    }

    public static OutboxMessage Create<TEvent>(TEvent @event, string routingKey, DateTimeOffset occurredAt)
        where TEvent : notnull =>
        new()
        {
            Id = Guid.CreateVersion7(occurredAt),
            Type = typeof(TEvent).Name,
            RoutingKey = routingKey,
            Payload = JsonSerializer.Serialize(@event, JsonSerializerOptions.Web),
            OccurredAt = occurredAt,
            TraceParent = ObservabilityExtensions.CurrentTraceParent(),
        };

    public void MarkPublished(DateTimeOffset at) => PublishedAt = at;

    public void RecordFailedAttempt() => Attempts++;
}
