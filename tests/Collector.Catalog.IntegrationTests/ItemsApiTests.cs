using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Collector.Catalog.Api.Domain;
using Collector.Catalog.Api.Features.Items;
using Collector.Catalog.Testing;
using Collector.Contracts.Events;
using Microsoft.EntityFrameworkCore;

namespace Collector.Catalog.IntegrationTests;

public sealed class ItemsApiTests(CatalogApiFixture fixture) : CatalogApiTestBase(fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private async Task<ItemDetails> CreateItemAs(TestUser seller, CreateItemRequest request)
    {
        using var client = Api.CreateClientFor(seller);
        using var response = await client.PostAsJsonAsync("/api/items", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ItemDetails>(Json))!;
    }

    [Fact]
    public async Task Created_item_is_persisted_and_listed_in_the_public_catalog()
    {
        var created = await CreateItemAs(TestUsers.Alice, ItemRequests.Valid());

        using var anonymous = Api.CreateClient();
        var page = await anonymous.GetFromJsonAsync<PagedResult<ItemSummary>>("/api/items", Json);

        var summary = Assert.Single(page!.Items);
        Assert.Equal(created.Id, summary.Id);
        Assert.Equal("alice", summary.SellerPseudonym);
        Assert.Equal(ItemStatus.Published, created.Status);
        Assert.Equal(114.00m, created.SellerNetAmount);
    }

    [Fact]
    public async Task Public_responses_never_contain_the_seller_identifier()
    {
        var created = await CreateItemAs(TestUsers.Alice, ItemRequests.Valid());

        using var anonymous = Api.CreateClient();
        var list = await anonymous.GetStringAsync(new Uri("/api/items", UriKind.Relative));
        var detail = await anonymous.GetStringAsync(new Uri($"/api/items/{created.Id}", UriKind.Relative));

        Assert.DoesNotContain(TestUsers.Alice.Id, list, StringComparison.Ordinal);
        Assert.DoesNotContain(TestUsers.Alice.Id, detail, StringComparison.Ordinal);
        Assert.DoesNotContain("sellerNetAmount\":1", detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Item_in_manual_review_is_visible_to_its_owner_only()
    {
        var created = await CreateItemAs(TestUsers.Alice, ItemRequests.Valid(price: 15_000m, categorySlug: "posters"));
        Assert.Equal(ItemStatus.ManualReview, created.Status);

        using var anonymous = Api.CreateClient();
        using var owner = Api.CreateClientFor(TestUsers.Alice);
        using var other = Api.CreateClientFor(TestUsers.Bob);
        var uri = new Uri($"/api/items/{created.Id}", UriKind.Relative);

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(uri)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(uri)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(uri)).StatusCode);
    }

    [Fact]
    public async Task Catalog_is_paginated_with_a_bounded_page_size()
    {
        for (var i = 0; i < 3; i++)
        {
            await CreateItemAs(TestUsers.Alice, ItemRequests.Valid(title: $"Figurine numéro {i + 1}"));
        }

        using var anonymous = Api.CreateClient();
        var page2 = await anonymous.GetFromJsonAsync<PagedResult<ItemSummary>>("/api/items?page=2&pageSize=2", Json);
        var huge = await anonymous.GetFromJsonAsync<PagedResult<ItemSummary>>("/api/items?pageSize=100000", Json);

        Assert.Equal((2, 2, 3, 1), (page2!.Page, page2.PageSize, page2.TotalCount, page2.Items.Count));
        Assert.Equal(ItemEndpoints.MaxPageSize, huge!.PageSize);
    }

    [Fact]
    public async Task Price_change_writes_history_and_outbox_in_the_same_transaction()
    {
        var created = await CreateItemAs(TestUsers.Alice, ItemRequests.Valid(price: 120m));
        using var client = Api.CreateClientFor(TestUsers.Alice);

        using var response = await client.PatchAsJsonAsync($"/api/items/{created.Id}/price", new ChangePriceRequest(95m));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (history, outbox) = await Api.WithDbAsync(async db =>
            (await db.PriceChanges.Where(p => p.ItemId == created.Id).ToListAsync(),
             await db.OutboxMessages.ToListAsync()));
        Assert.Single(history);
        var message = Assert.Single(outbox);
        Assert.Equal(nameof(ItemPriceChanged), message.Type);
        Assert.Equal(ItemPriceChanged.RoutingKey, message.RoutingKey);
        Assert.Null(message.PublishedAt);
        var @event = JsonSerializer.Deserialize<ItemPriceChanged>(message.Payload, JsonSerializerOptions.Web)!;
        Assert.Equal((created.Id, TestUsers.Alice.Id, 120m, 95m), (@event.ItemId, @event.SellerId, @event.OldPrice, @event.NewPrice));
    }

    [Fact]
    public async Task Price_history_is_reserved_to_the_owner()
    {
        var created = await CreateItemAs(TestUsers.Alice, ItemRequests.Valid(price: 120m));
        using var alice = Api.CreateClientFor(TestUsers.Alice);
        using var bob = Api.CreateClientFor(TestUsers.Bob);
        await alice.PatchAsJsonAsync($"/api/items/{created.Id}/price", new ChangePriceRequest(95m));
        await alice.PatchAsJsonAsync($"/api/items/{created.Id}/price", new ChangePriceRequest(90m));

        var history = await alice.GetFromJsonAsync<List<PriceChangeView>>($"/api/items/{created.Id}/price-history", Json);
        using var forbidden = await bob.GetAsync(new Uri($"/api/items/{created.Id}/price-history", UriKind.Relative));

        Assert.Equal([(120m, 95m), (95m, 90m)], history!.Select(h => (h.OldPrice, h.NewPrice)));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Concurrent_price_changes_do_not_overwrite_each_other_silently()
    {
        var created = await CreateItemAs(TestUsers.Alice, ItemRequests.Valid(price: 120m));
        using var client = Api.CreateClientFor(TestUsers.Alice);

        var responses = await Task.WhenAll(Enumerable.Range(1, 10).Select(i =>
            client.PatchAsJsonAsync($"/api/items/{created.Id}/price", new ChangePriceRequest(100m + i))));

        // Chaque succès correspond exactement à une ligne d'historique et à un message d'outbox
        var succeeded = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        var (historyCount, outboxCount) = await Api.WithDbAsync(async db =>
            (await db.PriceChanges.CountAsync(), await db.OutboxMessages.CountAsync()));
        Assert.Equal(succeeded, historyCount);
        Assert.Equal(succeeded, outboxCount);
        foreach (var r in responses)
        {
            r.Dispose();
        }
    }

    [Fact]
    public async Task Unknown_item_returns_404()
    {
        using var client = Api.CreateClientFor(TestUsers.Alice);

        using var response = await client.PatchAsJsonAsync($"/api/items/{Guid.NewGuid()}/price", new ChangePriceRequest(10m));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Categories_are_listed_publicly()
    {
        using var anonymous = Api.CreateClient();

        var json = await anonymous.GetStringAsync(new Uri("/api/categories", UriKind.Relative));

        Assert.Contains("\"figurines\"", json, StringComparison.Ordinal);
        Assert.Contains("\"posters\"", json, StringComparison.Ordinal);
    }
}
