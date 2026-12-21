using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Collector.Catalog.Api.Features.Items;
using Collector.Testing;

namespace Collector.AcceptanceTests.Support;

/// <summary>Réponse HTTP capturée pour les assertions.</summary>
public sealed record ApiResponse(HttpStatusCode StatusCode, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
}

/// <summary>
/// État d'un scénario et pilotage de l'API (injecté par Reqnroll, une instance par scénario).
/// Les étapes ne parlent qu'à l'API HTTP, comme le ferait un client réel.
/// </summary>
public sealed class CatalogDriver
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public TestUser? CurrentUser { get; set; }
    public TestUser? ItemOwner { get; private set; }
    public Guid? CurrentItemId { get; private set; }
    public decimal? InitialPrice { get; private set; }
    public decimal? LastRequestedPrice { get; private set; }
    public ApiResponse? LastResponse { get; private set; }
    public Dictionary<string, List<Guid>> ItemsByCategory { get; } = [];
    public List<Guid> PublishedItems { get; } = [];

    /// <summary>Convertit un montant écrit à la française ("9 000,00") en décimal.</summary>
    public static decimal ParseAmount(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
            .Replace("\u202F", string.Empty, StringComparison.Ordinal);
        return decimal.Parse(normalized, NumberStyles.Number, French);
    }

    public static string StatusCodeOf(string frenchStatus) => frenchStatus switch
    {
        "Publié" => "Published",
        "Refusé" => "Rejected",
        "En revue manuelle" => "ManualReview",
        _ => throw new ArgumentOutOfRangeException(nameof(frenchStatus), frenchStatus, "Statut inconnu"),
    };

    public Task<ApiResponse> SendAsync(HttpMethod method, string url, TestUser? user, object? body = null) =>
        SendAsync(Hooks.Catalog.CreateClientFor(user), method, url, body);

    /// <summary>Requête vers le service Notifications (abonnements, espace personnel).</summary>
    public Task<ApiResponse> SendToNotificationsAsync(HttpMethod method, string url, TestUser? user) =>
        SendAsync(Hooks.Notifications.CreateClientFor(user), method, url, body: null);

    private async Task<ApiResponse> SendAsync(HttpClient httpClient, HttpMethod method, string url, object? body)
    {
        using var client = httpClient;
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        }

        using var response = await client.SendAsync(request);
        LastResponse = new ApiResponse(response.StatusCode, await response.Content.ReadAsStringAsync());
        return LastResponse;
    }

    public async Task<ApiResponse> SubmitItemAsync(TestUser? seller, CreateItemRequest request)
    {
        var response = await SendAsync(HttpMethod.Post, "/api/items", seller, request);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            var id = response.Json.GetProperty("id").GetGuid();
            CurrentItemId = id;
            ItemOwner = seller;
            InitialPrice = request.Price;
            var slug = request.CategorySlug!;
            if (!ItemsByCategory.TryGetValue(slug, out var ids))
            {
                ItemsByCategory[slug] = ids = [];
            }

            ids.Add(id);
            if (response.Json.GetProperty("status").GetString() == "Published")
            {
                PublishedItems.Add(id);
            }
        }

        return response;
    }

    public Task<ApiResponse> ChangePriceAsync(TestUser user, decimal newPrice)
    {
        LastRequestedPrice = newPrice;
        return SendAsync(HttpMethod.Patch, $"/api/items/{CurrentItemId}/price", user, new ChangePriceRequest(newPrice));
    }

    /// <summary>Détail de l'article courant tel que le voit son vendeur (sans modifier LastResponse).</summary>
    public async Task<JsonElement> GetCurrentItemAsOwnerAsync()
    {
        var previous = LastResponse;
        var response = await SendAsync(HttpMethod.Get, $"/api/items/{CurrentItemId}", ItemOwner);
        LastResponse = previous;
        Xunit.Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Json;
    }

    public async Task<List<Guid>> GetPublicCatalogIdsAsync(string? category = null)
    {
        var previous = LastResponse;
        var url = category is null ? "/api/items?pageSize=100" : $"/api/items?pageSize=100&category={category}";
        var response = await SendAsync(HttpMethod.Get, url, user: null);
        LastResponse = previous;
        return [.. response.Json.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid())];
    }
}
