using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Collector.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Collector.Catalog.IntegrationTests;

/// <summary>Validation des jetons : chaque service vérifie lui-même signature, audience et expiration.</summary>
public sealed class SecurityTests(CatalogApiFixture fixture) : CatalogApiTestBase(fixture)
{
    private async Task<HttpStatusCode> PostItemWithToken(string token)
    {
        using var client = Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.PostAsJsonAsync("/api/items", ItemRequests.Valid());
        return response.StatusCode;
    }

    [Fact]
    public async Task Valid_seller_token_is_accepted() =>
        Assert.Equal(HttpStatusCode.Created, await PostItemWithToken(TestTokens.Create(TestUsers.Alice)));

    [Fact]
    public async Task Expired_token_is_rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            await PostItemWithToken(TestTokens.Create(TestUsers.Alice, lifetime: TimeSpan.FromMinutes(-10))));

    [Fact]
    public async Task Token_for_another_audience_is_rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            await PostItemWithToken(TestTokens.Create(TestUsers.Alice, audience: "another-api")));

    [Fact]
    public async Task Tampered_token_is_rejected()
    {
        var token = TestTokens.Create(TestUsers.Claire);
        var parts = token.Split('.');
        // Remplace la charge utile par celle d'un jeton vendeur, en gardant la signature d'origine
        var sellerPayload = TestTokens.Create(TestUsers.Alice).Split('.')[1];
        var forged = $"{parts[0]}.{sellerPayload}.{parts[2]}";

        Assert.Equal(HttpStatusCode.Unauthorized, await PostItemWithToken(forged));
    }

    [Fact]
    public async Task Unsigned_token_is_rejected()
    {
        var payload = TestTokens.Create(TestUsers.Alice).Split('.')[1];
        var unsigned = $"eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.{payload}.";

        Assert.Equal(HttpStatusCode.Unauthorized, await PostItemWithToken(unsigned));
    }

    [Fact]
    public async Task Error_responses_use_problem_details()
    {
        using var client = Api.CreateClientFor(TestUsers.Alice);

        using var response = await client.PostAsJsonAsync("/api/items", ItemRequests.Valid() with { Price = 0m });

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // comportement de l'environnement Development (exception levée puis traitée)
    public async Task Malformed_body_is_a_client_error_not_a_server_error(bool throwOnBadRequest)
    {
        await using var api = Api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = throwOnBadRequest)));
        using var client = TestAuthentication.Authorize(api.CreateClient(), TestUsers.Alice);
        // Corps encodé en Latin-1 au lieu d'UTF-8 (cas réel d'un client Windows PowerShell 5.1)
        using var content = new ByteArrayContent(Encoding.Latin1.GetBytes("{\"title\":\"Figurine très rare\"}"));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await client.PostAsync(new Uri("/api/items", UriKind.Relative), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Constat du scan DAST (OWASP ZAP, 19/12/2026) : un NUL dans un paramètre atteignait PostgreSQL, qui le refuse
    // (« invalid byte sequence for encoding UTF8: 0x00 ») : erreur 500 déclenchable sans authentification.
    [Theory]
    [InlineData("%00")]
    [InlineData("figurines%00")]
    [InlineData("figurines'%20OR%20'1'='1")]
    public async Task Invalid_category_filter_is_a_client_error_not_a_server_error(string category)
    {
        using var client = Api.CreateClient();

        using var response = await client.GetAsync(new Uri($"/api/items?category={category}", UriKind.Relative));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/api/items")]          // succès
    [InlineData("/api/items?category=%00")] // erreur de validation
    [InlineData("/api/inconnue")]       // 404
    public async Task Security_headers_are_set_by_the_service_itself(string path)
    {
        using var client = Api.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("same-origin", response.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
    }

    [Fact]
    public async Task Nul_character_in_submitted_item_is_a_client_error_not_a_server_error()
    {
        using var client = Api.CreateClientFor(TestUsers.Alice);

        using var response = await client.PostAsJsonAsync("/api/items", ItemRequests.Valid() with { Title = "Figurine\0 rare" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
