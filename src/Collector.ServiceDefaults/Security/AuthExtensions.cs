using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Collector.ServiceDefaults.Security;

public static class Roles
{
    public const string Buyer = "buyer";
    public const string Seller = "seller";
    public const string Admin = "admin";
}

public static class Policies
{
    public const string Seller = "seller";
    public const string Buyer = "buyer";
}

/// <summary>Options d'authentification (section "Auth" de la configuration).</summary>
public sealed class AuthOptions
{
    /// <summary>URL du realm Keycloak, ex. https://auth.collector.local/realms/collector.</summary>
    public string? Authority { get; set; }

    /// <summary>
    /// Adresse des métadonnées OIDC si elle diffère de l'Authority (ex. accès interne au cluster
    /// alors que l'émetteur des jetons est l'URL publique).
    /// </summary>
    public string? MetadataAddress { get; set; }

    /// <summary>Audience attendue dans les jetons (client Keycloak de l'API).</summary>
    public string Audience { get; set; } = "collector-api";

    public bool RequireHttpsMetadata { get; set; } = true;
}

public static class AuthExtensions
{
    /// <summary>
    /// Authentification par jeton JWT émis par Keycloak : signature (clés publiques JWKS), émetteur,
    /// audience et expiration sont vérifiés par le service lui-même (pas de confiance implicite envers l'Ingress).
    /// </summary>
    public static IServiceCollection AddCollectorAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configuration lue à la résolution des options (et non au démarrage) : surchargeable par les tests
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(o =>
            {
                var auth = configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
                if (!string.IsNullOrWhiteSpace(auth.Authority))
                {
                    o.Authority = auth.Authority;
                }

                if (!string.IsNullOrWhiteSpace(auth.MetadataAddress))
                {
                    o.MetadataAddress = auth.MetadataAddress;
                }

                o.Audience = auth.Audience;
                o.RequireHttpsMetadata = auth.RequireHttpsMetadata;
                // Métadonnées et JWKS lus en HTTPS auprès de Keycloak, certificat vérifié par l'AC interne (R-06)
                if (InternalCertificateAuthority.CreateValidator(configuration) is { } validator)
                {
                    o.BackchannelHttpHandler = new SocketsHttpHandler
                    {
                        SslOptions = { RemoteCertificateValidationCallback = validator },
                        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                    };
                }

                // Conserve les noms de claims OIDC ("sub", "roles"…) sans les traduire en URI WS-*
                o.MapInboundClaims = false;
                o.TokenValidationParameters.NameClaimType = "preferred_username";
                // Rôles du realm, exposés par Keycloak dans le claim "roles" (mapper du client collector-api)
                o.TokenValidationParameters.RoleClaimType = "roles";
                o.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Seller, p => p.RequireAuthenticatedUser().RequireRole(Roles.Seller))
            .AddPolicy(Policies.Buyer, p => p.RequireAuthenticatedUser().RequireRole(Roles.Buyer));

        return services;
    }

    /// <summary>Identifiant stable de l'utilisateur (claim "sub").</summary>
    public static string? GetUserId(this ClaimsPrincipal user) => user.FindFirstValue("sub");

    /// <summary>Pseudonyme public : jamais l'email ni le nom réel (RG-12).</summary>
    public static string GetPseudonym(this ClaimsPrincipal user) =>
        user.FindFirstValue("preferred_username") ?? "vendeur";
}
