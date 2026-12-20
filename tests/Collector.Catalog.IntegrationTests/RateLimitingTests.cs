using System.Net;
using System.Net.Http.Json;
using Collector.Testing;
using Microsoft.AspNetCore.Hosting;

namespace Collector.Catalog.IntegrationTests;

/// <summary>
/// Limite d'écritures par utilisateur (R-07, docs/08) : un compte qui dépasse son quota reçoit des 429,
/// sans effet sur les autres comptes ni sur la lecture du catalogue.
/// </summary>
public sealed class RateLimitingTests(CatalogApiFixture fixture) : CatalogApiTestBase(fixture)
{
    private const int Limit = 3;

    [Fact]
    public async Task Abusive_seller_is_throttled_without_affecting_other_users()
    {
        // Hôte dédié (même base) : son limiteur est neuf et réglé à 3 écritures par minute
        await using var api = Api.WithWebHostBuilder(b => b.UseSetting("RateLimiting:UserWrites:PermitLimit", $"{Limit}"));
        using var alice = TestAuthentication.Authorize(api.CreateClient(), TestUsers.Alice);
        using var bob = TestAuthentication.Authorize(api.CreateClient(), TestUsers.Bob);

        for (var i = 0; i < Limit; i++)
        {
            using var accepted = await alice.PostAsJsonAsync("/api/items", ItemRequests.Valid());
            Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        }

        using var throttled = await alice.PostAsJsonAsync("/api/items", ItemRequests.Valid());
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.Equal("application/problem+json", throttled.Content.Headers.ContentType?.MediaType);
        Assert.True(throttled.Headers.RetryAfter?.Delta > TimeSpan.Zero, "en-tête Retry-After attendu");

        // Le voisin écrit normalement, et la lecture n'est pas limitée
        using var neighbour = await bob.PostAsJsonAsync("/api/items", ItemRequests.Valid());
        Assert.Equal(HttpStatusCode.Created, neighbour.StatusCode);
        using var read = await alice.GetAsync(new Uri("/api/items", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        // Une requête refusée n'a rien écrit : 3 articles d'Alice et 1 de Bob
        Assert.Equal(Limit + 1, await Api.WithDbAsync(db => Task.FromResult(db.Items.Count())));
    }
}
