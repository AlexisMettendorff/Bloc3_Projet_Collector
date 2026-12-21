using System.Globalization;
using System.Threading.RateLimiting;
using Collector.ServiceDefaults.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Collector.ServiceDefaults.Hosting;

/// <summary>Limite d'écritures par utilisateur (section <c>RateLimiting:UserWrites</c> de la configuration).</summary>
public sealed class UserWriteLimitOptions
{
    /// <summary>Nombre d'écritures autorisées par utilisateur sur la fenêtre glissante.</summary>
    public int PermitLimit { get; set; } = 30;

    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Anti-abus par utilisateur (R-07, docs/08) : la limite de Traefik, par IP source, ne distingue pas les
/// utilisateurs derrière une même IP (réseau d'entreprise, répartiteur qui ne préserve pas l'IP) et ne freine pas
/// un compte qui change d'IP. Ici, chaque compte (claim <c>sub</c> du jeton validé) a son propre quota d'écritures :
/// un compte abusif reçoit des 429 sans pénaliser ses voisins.
/// </summary>
public static class RateLimitingExtensions
{
    /// <summary>Politique à poser sur les endpoints d'écriture (création, modification, abonnement).</summary>
    public const string UserWritesPolicy = "user-writes";

    // La fenêtre glissante restitue les écritures segment par segment (10 s pour une fenêtre d'une minute)
    private const int SegmentsPerWindow = 6;

    public static IServiceCollection AddCollectorRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<UserWriteLimitOptions>(configuration.GetSection("RateLimiting:UserWrites"));
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = WriteRejectionAsync;
            o.AddPolicy(UserWritesPolicy, context =>
            {
                // Le limiteur s'exécute après l'autorisation : les écritures n'arrivent ici qu'authentifiées
                var userId = context.User.GetUserId();
                if (userId is null)
                {
                    return RateLimitPartition.GetNoLimiter(string.Empty);
                }

                var limit = context.RequestServices.GetRequiredService<IOptionsMonitor<UserWriteLimitOptions>>().CurrentValue;
                return RateLimitPartition.GetSlidingWindowLimiter(userId, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = limit.PermitLimit,
                    Window = limit.Window,
                    SegmentsPerWindow = SegmentsPerWindow,
                    // Pas de file d'attente : une rafale est refusée tout de suite au lieu d'occuper le serveur
                    QueueLimit = 0,
                });
            });
        });
        return services;
    }

    /// <summary>À placer après l'autorisation, pour que l'utilisateur soit connu.</summary>
    public static IApplicationBuilder UseCollectorRateLimiting(this IApplicationBuilder app) => app.UseRateLimiter();

    private static async ValueTask WriteRejectionAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        var http = rejected.HttpContext;
        // Le limiteur à fenêtre glissante ne fournit pas de délai : on indique la durée d'un segment, au bout de
        // laquelle des écritures redeviennent disponibles
        var retryAfter = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay)
            ? delay
            : http.RequestServices.GetRequiredService<IOptionsMonitor<UserWriteLimitOptions>>().CurrentValue.Window / SegmentsPerWindow;
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        var problems = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Trop de requêtes",
                Detail = "Limite d'opérations atteinte pour ce compte. Réessayez dans quelques instants.",
            },
        });
    }
}
