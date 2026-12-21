using System.Text;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace Collector.Testing;

/// <summary>Message lu dans une file pendant un test.</summary>
public sealed record ReceivedMessage(string? MessageId, string? Type, string? ContentType, bool Persistent, string Body);

/// <summary>
/// RabbitMQ 4.3 éphémère (Testcontainers), configuré avec le fichier de définitions de développement
/// (<c>deploy/rabbitmq</c>) : même vhost, mêmes files quorum, même dead-letter exchange et mêmes
/// utilisateurs au moindre privilège. Les tests vérifient donc aussi les droits de chaque service.
/// </summary>
public sealed class RabbitMqTestBroker : IAsyncDisposable
{
    public const string VirtualHost = "collector";
    public const string NotificationsQueue = "notifications.item-price-changed";
    public const string FraudQueue = "fraud.item-price-changed";
    public const string DeadLetterQueue = "catalog.events.dead-letters";

    // Comptes déclarés dans deploy/rabbitmq/definitions.json (valeurs de développement uniquement)
    public static readonly (string User, string Password) Admin = ("admin", "dev-only-rabbit-admin-pwd");
    public static readonly (string User, string Password) Catalog = ("catalog", "dev-only-catalog-amqp-pwd");
    public static readonly (string User, string Password) Notifications = ("notifications", "dev-only-notifications-amqp-pwd");
    public static readonly (string User, string Password) Fraud = ("fraud", "dev-only-fraud-amqp-pwd");

    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4.3.4-management-alpine")
        .WithResourceMapping(
            new FileInfo(Path.Combine(AppContext.BaseDirectory, "rabbitmq", "definitions.json")),
            new FileInfo("/etc/rabbitmq/definitions.json"))
        .WithResourceMapping(
            new FileInfo(Path.Combine(AppContext.BaseDirectory, "rabbitmq", "rabbitmq.conf")),
            new FileInfo("/etc/rabbitmq/conf.d/90-collector.conf"))
        .Build();

    private IConnection? _adminConnection;

    public Task StartAsync() => _container.StartAsync();

    public string UriFor((string User, string Password) account) =>
        $"amqp://{account.User}:{account.Password}@{_container.Hostname}:{_container.GetMappedPublicPort(5672)}/{VirtualHost}";

    /// <summary>Vide les files entre deux tests (les files sont durables et partagées par la classe de tests).</summary>
    public async Task PurgeAllAsync()
    {
        await using var channel = await (await AdminConnectionAsync()).CreateChannelAsync();
        foreach (var queue in new[] { NotificationsQueue, FraudQueue, DeadLetterQueue })
        {
            await channel.QueuePurgeAsync(queue);
        }
    }

    public async Task<uint> MessageCountAsync(string queue)
    {
        await using var channel = await (await AdminConnectionAsync()).CreateChannelAsync();
        return await channel.MessageCountAsync(queue);
    }

    /// <summary>Publie un message brut sur catalog.events avec le compte du service Catalog.</summary>
    public async Task PublishAsync(string routingKey, string body, string? messageId, string type = "ItemPriceChanged")
    {
        await using var connection = await ConnectAsync(Catalog);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
        var properties = new BasicProperties
        {
            MessageId = messageId,
            Type = type,
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
        };
        await channel.BasicPublishAsync("catalog.events", routingKey, mandatory: true, properties, Encoding.UTF8.GetBytes(body));
    }

    /// <summary>
    /// Attend un message dans une file et le retire (acquitté), en se connectant avec le compte indiqué.
    /// Renvoie null si aucun message n'arrive avant l'expiration.
    /// </summary>
    public Task<ReceivedMessage?> WaitForMessageAsync(string queue, (string User, string Password) account, TimeSpan? timeout = null) =>
        WaitForMessageAsync(queue, account, _ => true, timeout);

    /// <summary>
    /// Variante filtrée : les messages qui ne correspondent pas (reliquats d'un test précédent publiés
    /// après la purge) sont retirés et ignorés.
    /// </summary>
    public async Task<ReceivedMessage?> WaitForMessageAsync(
        string queue, (string User, string Password) account, Func<ReceivedMessage, bool> match, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(match);
        await using var connection = await ConnectAsync(account);
        await using var channel = await connection.CreateChannelAsync();
        var deadline = DateTime.UtcNow + (timeout ?? Eventually.DefaultTimeout);
        do
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true);
            if (result is null)
            {
                await Task.Delay(100);
                continue;
            }

            var p = result.BasicProperties;
            var message = new ReceivedMessage(p.MessageId, p.Type, p.ContentType, p.Persistent, Encoding.UTF8.GetString(result.Body.Span));
            if (match(message))
            {
                return message;
            }
        }
        while (DateTime.UtcNow < deadline);

        return null;
    }

    public async Task<uint> ConsumerCountAsync(string queue)
    {
        await using var channel = await (await AdminConnectionAsync()).CreateChannelAsync();
        return await channel.ConsumerCountAsync(queue);
    }

    public Task<IConnection> ConnectAsync((string User, string Password) account) =>
        new ConnectionFactory { Uri = new Uri(UriFor(account)), ClientProvidedName = "collector-tests" }.CreateConnectionAsync();

    private async Task<IConnection> AdminConnectionAsync() => _adminConnection ??= await ConnectAsync(Admin);

    public async ValueTask DisposeAsync()
    {
        if (_adminConnection is not null)
        {
            await _adminConnection.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}
