using System.Diagnostics;
using System.Diagnostics.Metrics;
using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.Api.Infrastructure;

/// <summary>
/// Traces et métriques propres au service Catalog (exportées par OpenTelemetry, affichées dans Grafana).
/// </summary>
public sealed class CatalogTelemetry
{
    public const string Name = "Collector.Catalog";

    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Counter<long> _itemsSubmitted;
    private readonly Counter<long> _priceChanges;
    private readonly Counter<long> _outboxPublished;
    private readonly Counter<long> _outboxFailures;
    private readonly Histogram<double> _outboxDelay;

    public CatalogTelemetry(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(Name);
        _itemsSubmitted = meter.CreateCounter<long>("collector.items.submitted", "{item}",
            "Articles soumis, par résultat du contrôle automatique");
        _priceChanges = meter.CreateCounter<long>("collector.items.price_changes", "{change}",
            "Changements de prix enregistrés");
        _outboxPublished = meter.CreateCounter<long>("collector.outbox.published", "{message}",
            "Messages de l'outbox confirmés par le broker");
        _outboxFailures = meter.CreateCounter<long>("collector.outbox.failures", "{failure}",
            "Échecs de publication (broker indisponible, message refusé)");
        _outboxDelay = meter.CreateHistogram<double>("collector.outbox.delay", "s",
            "Délai entre l'écriture d'un événement dans l'outbox et sa confirmation par le broker",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60] });
    }

    public void ItemSubmitted(ItemStatus status) =>
        _itemsSubmitted.Add(1, new KeyValuePair<string, object?>("status", status.ToString()));

    public void PriceChanged() => _priceChanges.Add(1);

    public void OutboxPublished(string eventType, TimeSpan delay)
    {
        _outboxPublished.Add(1, new KeyValuePair<string, object?>("event.type", eventType));
        _outboxDelay.Record(delay.TotalSeconds);
    }

    public void OutboxFailed() => _outboxFailures.Add(1);
}
