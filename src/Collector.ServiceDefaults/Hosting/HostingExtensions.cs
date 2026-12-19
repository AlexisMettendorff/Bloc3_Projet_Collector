using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Collector.ServiceDefaults.Hosting;

public static class HostingExtensions
{
    /// <summary>Étiquette des contrôles de santé pris en compte par la sonde de disponibilité.</summary>
    public const string ReadyTag = "ready";

    /// <summary>
    /// TLS terminé par l'Ingress (Traefik) : le service fait confiance aux en-têtes X-Forwarded-*.
    /// Le service n'est joignable que depuis l'Ingress (NetworkPolicy), d'où l'absence de liste de proxys connus.
    /// </summary>
    public static IServiceCollection AddCollectorForwardedHeaders(this IServiceCollection services) =>
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });

    /// <summary>
    /// Erreurs au format Problem Details (RFC 9457). Une requête mal formée (JSON illisible, encodage invalide)
    /// reste une erreur 400 du client, jamais une erreur 500 du serveur, quel que soit l'environnement.
    /// </summary>
    public static IServiceCollection AddCollectorProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.Configure<ExceptionHandlerOptions>(o =>
            o.StatusCodeSelector = ex => ex is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError);
        return services;
    }

    /// <summary>
    /// Sondes Kubernetes : liveness sans dépendance (redémarrer le pod ne répare pas une base indisponible),
    /// readiness avec les dépendances indispensables pour servir les requêtes.
    /// </summary>
    public static IEndpointRouteBuilder MapCollectorHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains(ReadyTag) });
        return endpoints;
    }
}
