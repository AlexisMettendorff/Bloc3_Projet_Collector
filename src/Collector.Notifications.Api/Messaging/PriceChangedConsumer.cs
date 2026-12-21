using System.Text.Json;
using Collector.Contracts.Events;
using Collector.ServiceDefaults.Messaging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Collector.Notifications.Api.Messaging;

/// <summary>Options du consommateur (section "Consumer").</summary>
public sealed class ConsumerOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>File propre au service, liée à <c>catalog.events</c> par l'infrastructure.</summary>
    public string Queue { get; set; } = "notifications.item-price-changed";

    /// <summary>Messages non acquittés en vol par réplica : borne la charge et répartit entre réplicas.</summary>
    public ushort PrefetchCount { get; set; } = 16;
}

/// <summary>
/// Consomme <see cref="ItemPriceChanged"/> sur la file du service Notifications.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Acquittement manuel, après le COMMIT : un message n'est retiré de la file qu'une fois traité.</item>
/// <item>Message invalide (sans MessageId, JSON illisible) : rejeté sans remise en file, donc routé vers la
/// <i>dead-letter queue</i> pour analyse.</item>
/// <item>Erreur transitoire (base indisponible…) : remis en file ; au-delà de 5 livraisons
/// (<c>x-delivery-limit</c> de la file quorum), RabbitMQ l'envoie dans la <i>dead-letter queue</i>.</item>
/// </list>
/// </remarks>
internal sealed partial class PriceChangedConsumer(
    RabbitMqConnectionProvider rabbitMq,
    IServiceScopeFactory scopeFactory,
    NotificationsTelemetry telemetry,
    IOptions<ConsumerOptions> options,
    ILogger<PriceChangedConsumer> logger) : BackgroundService
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);
    private readonly ConsumerOptions _options = options.Value;
    private IChannel? _channel;
    private CancellationToken _stoppingToken;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        _stoppingToken = stoppingToken;
        var attempt = 0;
        while (_channel is null)
        {
            try
            {
                await StartConsumingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Broker pas encore prêt au démarrage : la récupération automatique ne couvre que les coupures ultérieures
                attempt++;
                var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, Math.Min(attempt, 10)), MaxRetryDelay.TotalSeconds));
                LogConnectFailed(ex, attempt, delay.TotalSeconds);
                await Task.Delay(delay, stoppingToken);
            }
        }

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task StartConsumingAsync(CancellationToken ct)
    {
        var connection = await rabbitMq.GetConnectionAsync(ct);
        var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: _options.PrefetchCount, global: false, ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) => OnMessageAsync(channel, delivery);
        await channel.BasicConsumeAsync(_options.Queue, autoAck: false, consumer, ct);

        _channel = channel;
        LogConsuming(_options.Queue);
    }

    private async Task OnMessageAsync(IChannel channel, BasicDeliverEventArgs delivery)
    {
        if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var messageId) || !TryRead(delivery.Body, out var @event))
        {
            telemetry.MessageConsumed("rejected");
            LogRejected(delivery.BasicProperties.MessageId ?? "(aucun)");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, CancellationToken.None);
            return;
        }

        // Les accusés de réception (ack, nack, reject) ne sont jamais annulés, même pendant l'arrêt du service :
        // un ack annulé après le commit ferait relivrer un message déjà traité (sans danger grâce à l'idempotence,
        // mais inutile). Seul le traitement lui-même s'interrompt avec _stoppingToken.
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<PriceChangedHandler>();
            await handler.HandleAsync(messageId, @event, _stoppingToken);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            telemetry.MessageConsumed("failed");
            LogHandlingFailed(ex, messageId, delivery.Redelivered);
            if (channel.IsOpen)
            {
                await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
            }
        }
    }

    /// <summary>Lecture tolérante : un champ ajouté plus tard est ignoré, un titre absent est remplacé.</summary>
    internal static bool TryRead(ReadOnlyMemory<byte> body, out ItemPriceChanged @event)
    {
        @event = null!;
        try
        {
            var read = JsonSerializer.Deserialize<ItemPriceChanged>(body.Span, JsonSerializerOptions.Web);
            if (read is null || read.ItemId == Guid.Empty || string.IsNullOrEmpty(read.SellerId) || string.IsNullOrEmpty(read.Currency))
            {
                return false;
            }

            @event = read with { Title = read.Title ?? string.Empty };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        var channel = Interlocked.Exchange(ref _channel, null);
        if (channel is null)
        {
            return;
        }

        // Fermer le canal rend immédiatement les messages non acquittés à la file (traités par un autre réplica)
        try
        {
            if (channel.IsOpen)
            {
                await channel.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or RabbitMQ.Client.Exceptions.RabbitMQClientException)
        {
            LogChannelCloseFailed(ex);
        }

        channel.Dispose();
    }

    [LoggerMessage(EventId = 3105, Level = LogLevel.Debug, Message = "Fermeture du canal AMQP impossible à l'arrêt")]
    private partial void LogChannelCloseFailed(Exception exception);

    [LoggerMessage(EventId = 3101, Level = LogLevel.Information, Message = "Consommation de la file {Queue} démarrée")]
    private partial void LogConsuming(string queue);

    [LoggerMessage(EventId = 3102, Level = LogLevel.Warning,
        Message = "Connexion à RabbitMQ impossible (tentative {Attempt}), nouvel essai dans {DelaySeconds} s")]
    private partial void LogConnectFailed(Exception exception, int attempt, double delaySeconds);

    [LoggerMessage(EventId = 3103, Level = LogLevel.Warning,
        Message = "Message {MessageId} invalide : rejeté vers la dead-letter queue")]
    private partial void LogRejected(string messageId);

    [LoggerMessage(EventId = 3104, Level = LogLevel.Error,
        Message = "Échec du traitement du message {MessageId} (déjà livré : {Redelivered}), remis en file")]
    private partial void LogHandlingFailed(Exception exception, Guid messageId, bool redelivered);
}
