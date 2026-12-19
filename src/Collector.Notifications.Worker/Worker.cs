namespace Collector.Notifications.Worker;

/// <summary>
/// Consommateur des événements du catalogue (ex. ItemPriceChanged).
/// L'abonnement au broker de messages sera branché ici.
/// </summary>
internal sealed partial class Worker(ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger);
        await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notifications worker démarré, en attente d'événements")]
    private static partial void LogStarted(ILogger logger);
}
