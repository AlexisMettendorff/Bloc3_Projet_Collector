using System.Diagnostics;
using System.Globalization;
using System.Text;
using Collector.Contracts.Events;
using Collector.ServiceDefaults.Messaging;
using Collector.ServiceDefaults.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using RabbitMQ.Client;

namespace Collector.Catalog.Api.Infrastructure.Outbox;

/// <summary>Options de publication de l'outbox (section "Outbox").</summary>
public sealed class OutboxOptions
{
    /// <summary>Désactivable pour les tests qui ne concernent pas la messagerie.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Délai entre deux lectures de l'outbox lorsqu'elle est vide.</summary>
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Nombre maximal de messages publiés par transaction.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>Attente maximale entre deux tentatives quand le broker est indisponible.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Publie sur RabbitMQ les événements écrits dans l'outbox (pattern « transactional outbox »).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Les messages sont verrouillés avec <c>FOR UPDATE SKIP LOCKED</c> : plusieurs réplicas du service
/// (autoscaling) publient en parallèle sans jamais publier le même message en même temps.</item>
/// <item>Chaque publication attend la confirmation du broker (<i>publisher confirms</i>) et exige qu'au moins
/// une file reçoive le message (<c>mandatory</c>) : un message n'est marqué publié qu'une fois stocké durablement.</item>
/// <item>Garantie « au moins une fois » : un arrêt entre la confirmation et le COMMIT entraîne une seconde
/// publication ; les consommateurs dédupliquent grâce au <c>MessageId</c> (identifiant du message d'outbox).</item>
/// <item>En cas d'échec, le lot s'arrête (l'ordre est conservé) et la tentative est comptée ; reprise avec
/// une attente exponentielle plafonnée. Un message qui échoue toujours bloque la file : c'est voulu,
/// car cela signale une erreur de topologie ou de droits, à corriger plutôt qu'à contourner.</item>
/// </list>
/// </remarks>
internal sealed partial class OutboxPublisher(
    IServiceScopeFactory scopeFactory,
    RabbitMqConnectionProvider rabbitMq,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    CatalogTelemetry telemetry,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private const string AppId = "collector-catalog";
    private readonly OutboxOptions _options = options.Value;
    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        var consecutiveFailures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            int published;
            try
            {
                published = await PublishPendingAsync(stoppingToken);
                consecutiveFailures = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                consecutiveFailures++;
                var delay = RetryDelay(consecutiveFailures);
                LogPublishFailed(ex, consecutiveFailures, delay.TotalSeconds);
                await ResetChannelAsync();
                await Task.Delay(delay, clock, stoppingToken);
                continue;
            }

            // Lot complet : il reste probablement des messages, on enchaîne sans attendre
            if (published < _options.BatchSize)
            {
                await Task.Delay(_options.PollingInterval, clock, stoppingToken);
            }
        }
    }

    internal TimeSpan RetryDelay(int consecutiveFailures)
    {
        var seconds = Math.Pow(2, Math.Min(consecutiveFailures, 10));
        return TimeSpan.FromSeconds(Math.Min(seconds, _options.MaxRetryDelay.TotalSeconds));
    }

    private async Task<int> PublishPendingAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        List<OutboxMessage> batch;
        // Scrutation (une requête par seconde et par réplica) hors des traces, qu'elle noyait (A-09 : 77 % des
        // traces Catalog). Les publications restent tracées, rattachées à la requête d'origine.
        using (SuppressInstrumentationScope.Begin())
        {
            batch = await db.OutboxMessages
                .FromSql($"""
                    SELECT * FROM outbox_messages
                    WHERE published_at IS NULL
                    ORDER BY occurred_at
                    LIMIT {_options.BatchSize}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(ct);
        }

        if (batch.Count == 0)
        {
            return 0;
        }

        var published = 0;
        try
        {
            // Dans le bloc surveillé : un broker injoignable compte comme une tentative échouée (visible en base)
            var channel = await GetChannelAsync(ct);
            foreach (var message in batch)
            {
                // Rattache la publication à la trace de la requête d'origine ; le client RabbitMQ crée ensuite
                // son activité de publication et propage le contexte dans les en-têtes du message
                using var activity = CatalogTelemetry.ActivitySource.StartActivity(
                    "outbox publish", ActivityKind.Internal, ObservabilityExtensions.ParentFrom(message.TraceParent));
                activity?.SetTag("messaging.message.id", message.Id.ToString());
                activity?.SetTag("collector.outbox.attempts", message.Attempts);

                await channel.BasicPublishAsync(
                    CatalogEvents.Exchange,
                    message.RoutingKey,
                    mandatory: true,
                    BuildProperties(message),
                    Encoding.UTF8.GetBytes(message.Payload),
                    ct);
                var now = clock.GetUtcNow();
                message.MarkPublished(now);
                telemetry.OutboxPublished(message.Type, now - message.OccurredAt);
                published++;
            }
        }
        catch when (published < batch.Count)
        {
            telemetry.OutboxFailed();
            // Enregistre ce qui a été publié et compte l'échec, puis laisse la boucle appliquer l'attente
            batch[published].RecordFailedAttempt();
            await db.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
            throw;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        LogBatchPublished(published);
        return published;
    }

    private static BasicProperties BuildProperties(OutboxMessage message) => new()
    {
        MessageId = message.Id.ToString(),
        Type = message.Type,
        ContentType = CatalogEvents.ContentType,
        ContentEncoding = "utf-8",
        DeliveryMode = DeliveryModes.Persistent,
        Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
        AppId = AppId,
        Headers = new Dictionary<string, object?>
        {
            ["occurred-at"] = message.OccurredAt.ToString("O", CultureInfo.InvariantCulture),
        },
    };

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        await ResetChannelAsync();
        var connection = await rabbitMq.GetConnectionAsync(ct);
        _channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);
        return _channel;
    }

    private async Task ResetChannelAsync()
    {
        // Échange atomique : la boucle de publication et l'arrêt du service peuvent fermer le canal en même temps
        var channel = Interlocked.Exchange(ref _channel, null);
        if (channel is null)
        {
            return;
        }

        try
        {
            if (channel.IsOpen)
            {
                await channel.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogChannelCloseFailed(ex);
        }
        finally
        {
            channel.Dispose();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await ResetChannelAsync();
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Debug, Message = "Outbox : {Count} message(s) publié(s)")]
    private partial void LogBatchPublished(int count);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Warning,
        Message = "Outbox : échec de publication (tentative consécutive {Failures}), nouvel essai dans {DelaySeconds} s")]
    private partial void LogPublishFailed(Exception exception, int failures, double delaySeconds);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Debug, Message = "Outbox : fermeture du canal AMQP impossible")]
    private partial void LogChannelCloseFailed(Exception exception);
}
