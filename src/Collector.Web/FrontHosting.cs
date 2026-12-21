using Microsoft.Extensions.Options;

namespace Collector.Web;

/// <summary>Paramètres publics du front : fournisseur d'identité et client OIDC (aucun secret, client public).</summary>
public sealed class FrontOptions
{
    public const string Section = "Front";

    /// <summary>Realm Keycloak vu par le navigateur, ex. https://auth.collector.local/realms/collector.</summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>Client public Authorization Code + PKCE du realm (collector-web).</summary>
    public string ClientId { get; set; } = "collector-web";

    /// <summary>Port de gestion des sondes Kubernetes : le Service et l'Ingress n'exposent que le port applicatif.</summary>
    public int HealthPort { get; set; } = 8081;
}

/// <summary>Configuration publique lue par le front au démarrage (GET /config.json).</summary>
public sealed record FrontConfig(string Authority, string ClientId);

public static class FrontHosting
{
    /// <summary>
    /// Politique de contenu stricte : scripts et styles du seul site, aucun script en ligne, aucun cadre ;
    /// appels réseau limités au site (API derrière le même Ingress) et à Keycloak (échange du code contre les jetons).
    /// Trusted Types : le code n'utilise aucun « puits » HTML (innerHTML…), le navigateur refuse toute tentative.
    /// </summary>
    internal static string ContentSecurityPolicy(Uri authority) =>
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; " +
        $"connect-src 'self' {authority.GetLeftPart(UriPartial.Authority)}; form-action 'self'; " +
        "frame-ancestors 'none'; base-uri 'none'; require-trusted-types-for 'script'; trusted-types 'none'";

    public static WebApplicationBuilder AddFront(this WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
        builder.Services.AddHealthChecks();
        builder.Services.AddOptions<FrontOptions>()
            .Bind(builder.Configuration.GetSection(FrontOptions.Section))
            // Le front envoie le code d'autorisation et le vérificateur PKCE à cette adresse : HTTPS obligatoire
            .Validate(o => Uri.TryCreate(o.Authority, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps,
                "Front:Authority doit être une URL HTTPS absolue (realm Keycloak).")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ClientId), "Front:ClientId est obligatoire.")
            .Validate(o => o.HealthPort is > 0 and <= 65535, "Front:HealthPort doit être un port TCP valide.")
            .ValidateOnStart();
        return builder;
    }

    public static WebApplication UseFront(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<FrontOptions>>().Value;
        var authority = new Uri(options.Authority.TrimEnd('/'));
        var csp = ContentSecurityPolicy(authority);

        // Sondes sur le seul port de gestion : par l'Ingress, /health/* répond 404 (sonde A-00 de run-probes.sh)
        app.UseHealthChecks("/health/live", options.HealthPort);
        app.UseHealthChecks("/health/ready", options.HealthPort);

        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = csp;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return next(context);
        });

        // index.html pour « / » uniquement. Pas de repli SPA : le routage est fait dans l'URL après « # », un chemin
        // inconnu répond 404 (comme /openapi/v1.json ou /health/ready, que les sondes d'audit attendent en 404)
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // Pas d'empreinte dans les noms de fichiers : le navigateur revalide (ETag) à chaque chargement
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
        });

        var config = new FrontConfig(authority.ToString().TrimEnd('/'), options.ClientId);
        app.MapGet("/config.json", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return TypedResults.Ok(config);
        });

        return app;
    }
}
