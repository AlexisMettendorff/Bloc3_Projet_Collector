using System.Net;
using System.Net.Http.Json;
using Collector.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Collector.Web.Tests;

/// <summary>
/// Hôte du front de démonstration : en-têtes de sécurité, configuration publique, et surtout aucun repli SPA
/// (les sondes d'audit attendent un 404 sur /health/ready et /openapi/v1.json par l'Ingress, docs/08).
/// </summary>
public sealed class FrontHostingTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Authority = "https://auth.collector.local/realms/collector";

    [Fact]
    public async Task Root_serves_the_page_with_a_strict_content_security_policy()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("script-src 'self';", csp, StringComparison.Ordinal);
        Assert.Contains("connect-src 'self' https://auth.collector.local;", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("require-trusted-types-for 'script'", csp, StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.False(response.Headers.Contains("Server"));
    }

    [Theory]
    [InlineData("/app.js", "text/javascript")]
    [InlineData("/auth.js", "text/javascript")]
    [InlineData("/styles.css", "text/css")]
    public async Task Static_assets_are_served_and_revalidated(string path, string mediaType)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Theory]
    [InlineData("/health/ready")]
    [InlineData("/health/live")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/items/0193e5a0-0000-7000-8000-000000000001")]
    [InlineData("/index.html/../../appsettings.json")]
    public async Task Unknown_paths_and_health_checks_on_the_public_port_answer_404(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Public_configuration_exposes_only_the_authority_and_the_client()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/config.json", UriKind.Relative));
        var config = await response.Content.ReadFromJsonAsync<FrontConfig>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(new FrontConfig(Authority, "collector-web"), config);
    }

    [Theory]
    [InlineData("http://auth.collector.local/realms/collector")]
    [InlineData("auth.collector.local")]
    [InlineData("")]
    public void Startup_refuses_an_authority_that_is_not_https(string authority)
    {
        using var insecure = factory.WithWebHostBuilder(b => b.UseSetting("Front:Authority", authority));

        Assert.ThrowsAny<Exception>(() => insecure.CreateClient());
    }

    [Fact]
    public void Content_security_policy_allows_only_the_identity_provider_origin()
    {
        var csp = FrontHosting.ContentSecurityPolicy(new Uri("https://login.example.test:8443/realms/x"));

        Assert.Contains("connect-src 'self' https://login.example.test:8443;", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", csp, StringComparison.Ordinal);
    }
}
