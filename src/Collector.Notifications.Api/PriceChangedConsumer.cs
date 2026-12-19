namespace Collector.Notifications.Api;

/// <summary>
/// Consommateur de l'événement ItemPriceChanged (file notifications.item-price-changed).
/// L'abonnement RabbitMQ sera branché ici.
/// </summary>
internal sealed partial class PriceChangedConsumer(ILogger<PriceChangedConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger);
        await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Consommateur ItemPriceChanged démarré, en attente d'événements")]
    private static partial void LogStarted(ILogger logger);
}
