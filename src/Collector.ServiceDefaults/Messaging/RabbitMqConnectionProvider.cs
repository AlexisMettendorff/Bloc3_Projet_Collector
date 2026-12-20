using Collector.ServiceDefaults.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

namespace Collector.ServiceDefaults.Messaging;

/// <summary>
/// Connexion AMQP unique et partagée par le service (une connexion par processus, un canal par usage).
/// La connexion est ouverte à la première demande, puis rétablie automatiquement par le client
/// après une coupure réseau ou un redémarrage du broker (récupération automatique, consommateurs compris).
/// </summary>
/// <remarks>
/// URI lue dans <c>ConnectionStrings:RabbitMq</c>, ex. <c>amqps://catalog:***@rabbitmq:5671/collector</c>
/// (en Kubernetes, sans identifiants : ils sont lus dans des fichiers, voir <see cref="SecretFiles"/>).
/// Chaque service a son propre utilisateur au moindre privilège : aucun service n'a le droit <c>configure</c>,
/// la topologie appartient à l'infrastructure.
/// </remarks>
public sealed class RabbitMqConnectionProvider(IConfiguration configuration, IHostEnvironment environment) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is not null)
        {
            return _connection;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is null)
            {
                var uri = configuration.GetConnectionString("RabbitMq");
                if (string.IsNullOrWhiteSpace(uri))
                {
                    throw new InvalidOperationException("La chaîne de connexion 'RabbitMq' n'est pas configurée.");
                }

                var factory = new ConnectionFactory
                {
                    Uri = new Uri(uri),
                    ClientProvidedName = environment.ApplicationName,
                    AutomaticRecoveryEnabled = true,
                    TopologyRecoveryEnabled = true,
                    NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
                    RequestedHeartbeat = TimeSpan.FromSeconds(30),
                };
                // R-12 : en Kubernetes, l'URI ne contient pas d'identifiants, ils sont lus dans des fichiers
                factory.UseCollectorSecretFiles(configuration);
                // amqps:// (R-06) : certificat du broker vérifié par l'AC interne du cluster, nom compris
                if (factory.Ssl.Enabled && InternalCertificateAuthority.CreateValidator(configuration) is { } validator)
                {
                    factory.Ssl.CertificateValidationCallback = validator;
                }

                _connection = await factory.CreateConnectionAsync(cancellationToken);
            }

            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            // Arrêt du service : fermeture propre « au mieux », bornée, sans bloquer ni faire échouer l'arrêt du pod
            try
            {
                await _connection.CloseAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex) when (ex is OperationCanceledException or RabbitMQ.Client.Exceptions.RabbitMQClientException or IOException)
            {
                // Connexion déjà coupée ou broker injoignable : rien à libérer côté serveur
            }

            _connection.Dispose();
        }

        _lock.Dispose();
    }
}

public static class MessagingExtensions
{
    public static IServiceCollection AddCollectorRabbitMq(this IServiceCollection services) =>
        services.AddSingleton<RabbitMqConnectionProvider>();
}
