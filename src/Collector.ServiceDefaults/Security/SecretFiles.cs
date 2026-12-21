using Microsoft.Extensions.Configuration;
using Npgsql;
using RabbitMQ.Client;

namespace Collector.ServiceDefaults.Security;

/// <summary>
/// Identifiants lus dans des fichiers montés depuis un Secret Kubernetes (R-12 de docs/08), plutôt que dans des
/// variables d'environnement.
/// </summary>
/// <remarks>
/// <para>Pourquoi des fichiers :</para>
/// <list type="bullet">
/// <item>une variable d'environnement se retrouve dans les vidages mémoire, les outils de diagnostic et les
/// processus enfants ; un fichier n'est lu qu'au moment où l'on en a besoin ;</item>
/// <item>le kubelet met à jour un fichier monté quand le Secret change, alors qu'une variable reste figée jusqu'au
/// redémarrage. Le mot de passe est relu à chaque <b>nouvelle connexion</b> : une rotation ne demande aucun
/// redémarrage (les connexions déjà ouvertes restent authentifiées).</item>
/// </list>
/// <para>Activé par <c>Secrets:Directory</c>. Sans ce réglage (poste de développement, tests), les identifiants
/// restent dans les chaînes de connexion.</para>
/// </remarks>
public sealed class SecretFiles
{
    public const string DirectoryKey = "Secrets:Directory";
    public const string DatabaseUsername = "db-username";
    public const string DatabasePassword = "db-password";
    public const string AmqpUsername = "amqp-username";
    public const string AmqpPassword = "amqp-password";

    private readonly string _directory;

    private SecretFiles(string directory) => _directory = directory;

    /// <summary>Renvoie <c>null</c> si les secrets ne sont pas montés en fichiers.</summary>
    public static SecretFiles? FromConfiguration(IConfiguration configuration) =>
        configuration[DirectoryKey] is { Length: > 0 } directory ? new SecretFiles(directory) : null;

    public string Read(string name) => File.ReadAllText(PathOf(name)).Trim();

    public async ValueTask<string> ReadAsync(string name, CancellationToken cancellationToken) =>
        (await File.ReadAllTextAsync(PathOf(name), cancellationToken)).Trim();

    private string PathOf(string name)
    {
        // Noms fixés par le code, jamais par une entrée : un nom composé ne doit pas sortir du dossier
        if (name.Length == 0 || name != Path.GetFileName(name))
        {
            throw new ArgumentException($"Nom de secret invalide : '{name}'.", nameof(name));
        }

        return Path.Combine(_directory, name);
    }
}

public static class SecretFilesExtensions
{
    /// <summary>
    /// PostgreSQL : utilisateur et mot de passe lus dans les fichiers, le mot de passe à chaque ouverture de
    /// connexion physique (le pool en ouvre rarement : la lecture d'un petit fichier est négligeable).
    /// </summary>
    public static NpgsqlDataSourceBuilder UseCollectorSecretFiles(this NpgsqlDataSourceBuilder builder, IConfiguration configuration)
    {
        if (SecretFiles.FromConfiguration(configuration) is not { } secrets)
        {
            return builder;
        }

        builder.ConnectionStringBuilder.Username = secrets.Read(SecretFiles.DatabaseUsername);
        builder.UsePasswordProvider(
            _ => secrets.Read(SecretFiles.DatabasePassword),
            (_, cancellationToken) => secrets.ReadAsync(SecretFiles.DatabasePassword, cancellationToken));
        return builder;
    }

    /// <summary>RabbitMQ : identifiants relus à chaque connexion, reconnexion automatique comprise.</summary>
    public static ConnectionFactory UseCollectorSecretFiles(this ConnectionFactory factory, IConfiguration configuration)
    {
        if (SecretFiles.FromConfiguration(configuration) is { } secrets)
        {
            factory.CredentialsProvider = new FileCredentialsProvider(secrets);
        }

        return factory;
    }

    private sealed class FileCredentialsProvider(SecretFiles secrets) : ICredentialsProvider
    {
        public string Name => "fichiers";

        public async Task<Credentials> GetCredentialsAsync(CancellationToken cancellationToken = default) =>
            new(Name,
                await secrets.ReadAsync(SecretFiles.AmqpUsername, cancellationToken),
                await secrets.ReadAsync(SecretFiles.AmqpPassword, cancellationToken),
                validUntil: null);
    }
}
