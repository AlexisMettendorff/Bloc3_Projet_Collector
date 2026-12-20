using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;

namespace Collector.ServiceDefaults.Security;

/// <summary>
/// Confiance envers l'autorité de certification interne du cluster (R-06, docs/08) : les flux internes
/// (métadonnées OIDC et clés JWKS de Keycloak, AMQPS) sont chiffrés ET authentifiés par des certificats que
/// cert-manager émet avec cette AC. Le certificat présenté doit en descendre et porter le nom demandé.
/// </summary>
/// <remarks>
/// Chemin de l'AC (PEM) dans <c>Tls:CaCertificatePath</c>, monté depuis un Secret en Kubernetes. Sans ce réglage
/// (développement, tests), la validation standard du système s'applique. Seule cette AC est acceptée : une AC
/// publique, ou une autre AC du cluster, ne permet pas de se faire passer pour un service interne.
/// PostgreSQL n'en a pas besoin : Npgsql vérifie lui-même le certificat (<c>Root Certificate</c>).
/// </remarks>
public static class InternalCertificateAuthority
{
    public const string ConfigurationKey = "Tls:CaCertificatePath";

    /// <summary>Validateur à brancher sur un client TLS, ou <c>null</c> si aucune AC interne n'est configurée.</summary>
    public static RemoteCertificateValidationCallback? CreateValidator(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var path = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var authority = X509Certificate2.CreateFromPem(File.ReadAllText(path));
        return (_, certificate, _, errors) => IsTrusted(authority, certificate, errors);
    }

    /// <summary>
    /// Vrai si le certificat porte le nom attendu (contrôle fait par <see cref="SslStream"/>) et si sa chaîne
    /// remonte à <paramref name="authority"/>, et à elle seule.
    /// </summary>
    public static bool IsTrusted(X509Certificate2 authority, X509Certificate? certificate, SslPolicyErrors errors)
    {
        ArgumentNullException.ThrowIfNull(authority);
        // Nom absent ou différent du serveur demandé : refusé, quelle que soit l'AC
        if (certificate is null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        // AC interne sans liste de révocation publiée : les certificats sont courts (renouvelés par cert-manager)
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        using var leaf = new X509Certificate2(certificate);
        return chain.Build(leaf);
    }
}
