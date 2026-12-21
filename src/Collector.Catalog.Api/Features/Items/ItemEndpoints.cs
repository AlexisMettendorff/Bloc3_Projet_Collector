using System.Security.Claims;
using Collector.Catalog.Api.Domain;
using Collector.Catalog.Api.Infrastructure;
using Collector.Contracts.Events;
using Collector.ServiceDefaults.Hosting;
using Collector.ServiceDefaults.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Collector.Catalog.Api.Features.Items;

public static class ItemEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapItemEndpoints(this IEndpointRouteBuilder app)
    {
        var items = app.MapGroup("/api/items").WithTags("Articles");

        items.MapGet("/", ListPublishedItems)
            .AllowAnonymous()
            .WithName("ListItems")
            .WithSummary("US-01 — Consulter le catalogue (articles publiés, paginés)");

        items.MapGet("/{id:guid}", GetItem)
            .AllowAnonymous()
            .WithName("GetItem")
            .WithSummary("US-01 — Détail d'un article");

        items.MapPost("/", CreateItem)
            .RequireRateLimiting(RateLimitingExtensions.UserWritesPolicy)
            .RequireAuthorization(Policies.Seller)
            .WithName("CreateItem")
            .WithSummary("US-02/US-03 — Mettre un article en vente (contrôle automatique)");

        items.MapPatch("/{id:guid}/price", ChangePrice)
            .RequireRateLimiting(RateLimitingExtensions.UserWritesPolicy)
            .RequireAuthorization(Policies.Seller)
            .WithName("ChangeItemPrice")
            .WithSummary("US-04 — Modifier le prix d'un article");

        items.MapGet("/{id:guid}/price-history", GetPriceHistory)
            .RequireAuthorization(Policies.Seller)
            .WithName("GetItemPriceHistory")
            .WithSummary("US-04 — Historique des prix (vendeur propriétaire)");

        return app;
    }

    // US-01
    internal static async Task<Results<Ok<PagedResult<ItemSummary>>, ValidationProblem>> ListPublishedItems(
        CatalogDbContext db,
        string? category,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        // Paramètre public et anonyme : validé avant toute requête SQL (un NUL provoquait une erreur 500, scan ZAP)
        if (!string.IsNullOrEmpty(category) && !ItemRules.IsValidCategorySlug(category))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["category"] = [CreateItemValidator.InvalidCategory],
            });
        }

        var currentPage = Math.Max(page ?? 1, 1);
        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);

        var query = db.Items.AsNoTracking().Where(i => i.Status == ItemStatus.Published);
        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(i => i.Category!.Slug == category);
        }

        var total = await query.CountAsync(ct);
        var results = await query
            .OrderByDescending(i => i.PublishedAt).ThenBy(i => i.Id)
            .Skip((currentPage - 1) * size)
            .Take(size)
            .Select(i => new ItemSummary(
                i.Id, i.Title, i.Price, i.ShippingCost, i.Currency, i.Category!.Slug, i.SellerPseudonym,
                i.PhotoUrls.FirstOrDefault(), i.PublishedAt))
            .ToListAsync(ct);

        return TypedResults.Ok(new PagedResult<ItemSummary>(results, currentPage, size, total));
    }

    // US-01 : un article non publié n'est visible que par son vendeur
    internal static async Task<Results<Ok<ItemDetails>, NotFound>> GetItem(
        Guid id, CatalogDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var item = await db.Items.AsNoTracking().Include(i => i.Category).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        var isOwner = item.IsOwnedBy(user.GetUserId());
        if (item.Status != ItemStatus.Published && !isOwner)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(ItemDetails.From(item, isOwner));
    }

    // US-02 + US-03
    internal static async Task<Results<Created<ItemDetails>, ValidationProblem>> CreateItem(
        CreateItemRequest request,
        CatalogDbContext db,
        ClaimsPrincipal user,
        TimeProvider clock,
        CatalogTelemetry telemetry,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var errors = CreateItemValidator.Validate(request);
        var category = string.IsNullOrWhiteSpace(request.CategorySlug)
            ? null
            : await db.Categories.FirstOrDefaultAsync(c => c.Slug == request.CategorySlug, ct);
        if (category is null && !errors.ContainsKey("categorySlug"))
        {
            errors["categorySlug"] = ["La catégorie n'existe pas."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var item = Item.Submit(
            user.GetUserId()!,
            user.GetPseudonym(),
            category!,
            request.Title!,
            request.Description!,
            request.Price!.Value,
            request.ShippingCost!.Value,
            request.PhotoUrls!,
            clock.GetUtcNow());

        db.Items.Add(item);
        await db.SaveChangesAsync(ct);

        telemetry.ItemSubmitted(item.Status);
        loggerFactory.CreateLogger(typeof(ItemEndpoints)).LogItemSubmitted(item.Id, item.Status);
        return TypedResults.Created($"/api/items/{item.Id}", ItemDetails.From(item, forOwner: true));
    }

    // US-04
    internal static async Task<Results<Ok<ItemDetails>, NotFound, ForbidHttpResult, ValidationProblem, Conflict<string>>> ChangePrice(
        Guid id,
        ChangePriceRequest request,
        CatalogDbContext db,
        ClaimsPrincipal user,
        TimeProvider clock,
        CatalogTelemetry telemetry,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var item = await db.Items.Include(i => i.Category).FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        // RG-10 : seul le vendeur propriétaire modifie le prix
        if (!item.IsOwnedBy(user.GetUserId()))
        {
            return TypedResults.Forbid();
        }

        if (request.NewPrice is not { } newPrice)
        {
            return InvalidPrice();
        }

        var result = item.ChangePrice(newPrice, item.Category!, clock.GetUtcNow());
        switch (result.Outcome)
        {
            case PriceChangeOutcome.InvalidStatus:
                return TypedResults.Conflict($"Le prix d'un article au statut {item.Status} ne peut pas être modifié.");
            case PriceChangeOutcome.InvalidPrice:
                return InvalidPrice();
            case PriceChangeOutcome.Unchanged:
                return TypedResults.Ok(ItemDetails.From(item, forOwner: true));
            case PriceChangeOutcome.Changed:
            default:
                break;
        }

        // RG-11 : historique (via l'agrégat) + événement dans l'outbox, dans la même transaction
        db.OutboxMessages.Add(OutboxMessage.Create(result.Event!, ItemPriceChanged.RoutingKey, result.Event!.ChangedAt));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Conflict("L'article a été modifié entre-temps, rechargez-le puis réessayez.");
        }

        telemetry.PriceChanged();
        loggerFactory.CreateLogger(typeof(ItemEndpoints)).LogPriceChanged(item.Id, result.Event.OldPrice, result.Event.NewPrice);
        return TypedResults.Ok(ItemDetails.From(item, forOwner: true));
    }

    // US-04
    internal static async Task<Results<Ok<List<PriceChangeView>>, NotFound, ForbidHttpResult>> GetPriceHistory(
        Guid id, CatalogDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var sellerId = await db.Items.Where(i => i.Id == id).Select(i => i.SellerId).FirstOrDefaultAsync(ct);
        if (sellerId is null)
        {
            return TypedResults.NotFound();
        }

        if (!string.Equals(sellerId, user.GetUserId(), StringComparison.Ordinal))
        {
            return TypedResults.Forbid();
        }

        var history = await db.PriceChanges.AsNoTracking()
            .Where(p => p.ItemId == id)
            .OrderBy(p => p.ChangedAt)
            .Select(p => new PriceChangeView(p.OldPrice, p.NewPrice, p.ChangedAt))
            .ToListAsync(ct);

        return TypedResults.Ok(history);
    }

    private static ValidationProblem InvalidPrice() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            ["newPrice"] = [$"Le prix doit être supérieur à 0 et inférieur ou égal à {ItemRules.PriceMax} €, avec deux décimales au plus."],
        });
}

internal static partial class ItemLogs
{
    // Journalisation sans donnée personnelle : identifiants techniques uniquement
    [LoggerMessage(Level = LogLevel.Information, Message = "Article {ItemId} soumis, statut après contrôle automatique : {Status}")]
    public static partial void LogItemSubmitted(this ILogger logger, Guid itemId, ItemStatus status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Prix de l'article {ItemId} modifié : {OldPrice} -> {NewPrice}")]
    public static partial void LogPriceChanged(this ILogger logger, Guid itemId, decimal oldPrice, decimal newPrice);
}
