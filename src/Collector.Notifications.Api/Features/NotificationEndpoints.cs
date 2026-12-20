using System.Security.Claims;
using Collector.Notifications.Api.Domain;
using Collector.Notifications.Api.Infrastructure;
using Collector.ServiceDefaults.Hosting;
using Collector.ServiceDefaults.Security;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Collector.Notifications.Api.Features;

public sealed record SubscriptionView(Guid ItemId, DateTimeOffset Since);

public sealed record NotificationView(
    Guid Id,
    NotificationType Type,
    Guid ItemId,
    string ItemTitle,
    decimal OldPrice,
    decimal NewPrice,
    string Currency,
    DateTimeOffset OccurredAt,
    DateTimeOffset CreatedAt);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public static class NotificationEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Limite anti-abus : nombre maximal d'articles suivis par acheteur.</summary>
    public const int MaxSubscriptionsPerBuyer = 200;

    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        // US-05 : suivre / ne plus suivre un article (opérations idempotentes)
        var subscriptions = app.MapGroup("/api/subscriptions").WithTags("Abonnements").RequireAuthorization(Policies.Buyer)
            .RequireRateLimiting(RateLimitingExtensions.UserWritesPolicy);
        subscriptions.MapPut("/items/{itemId:guid}", Follow)
            .WithSummary("Suivre un article")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        subscriptions.MapDelete("/items/{itemId:guid}", Unfollow)
            .WithSummary("Ne plus suivre un article");

        // Espace personnel de l'acheteur
        var me = app.MapGroup("/api/me").WithTags("Espace personnel").RequireAuthorization(Policies.Buyer);
        me.MapGet("/subscriptions", ListSubscriptions).WithSummary("Articles suivis");
        me.MapGet("/notifications", ListNotifications).WithSummary("Notifications reçues (US-06)");

        return app;
    }

    internal static async Task<Results<NoContent, ForbidHttpResult, Conflict<string>>> Follow(
        Guid itemId, NotificationsDbContext db, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct)
    {
        if (user.GetUserId() is not { } buyerId)
        {
            return TypedResults.Forbid();
        }

        var alreadyFollowing = await db.Subscriptions.AnyAsync(s => s.BuyerId == buyerId && s.ItemId == itemId, ct);
        if (alreadyFollowing)
        {
            return TypedResults.NoContent();
        }

        if (await db.Subscriptions.CountAsync(s => s.BuyerId == buyerId, ct) >= MaxSubscriptionsPerBuyer)
        {
            return TypedResults.Conflict($"Vous suivez déjà {MaxSubscriptionsPerBuyer} articles, le maximum autorisé.");
        }

        // L'existence de l'article n'est pas vérifiée : ce serait un appel synchrone vers Catalog (couplage).
        // Suivre un identifiant inconnu est sans effet : aucun événement ne lui correspondra.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO subscriptions (buyer_id, item_id, created_at)
            VALUES ({buyerId}, {itemId}, {clock.GetUtcNow()})
            ON CONFLICT DO NOTHING
            """,
            ct);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<NoContent, ForbidHttpResult>> Unfollow(
        Guid itemId, NotificationsDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetUserId() is not { } buyerId)
        {
            return TypedResults.Forbid();
        }

        await db.Subscriptions.Where(s => s.BuyerId == buyerId && s.ItemId == itemId).ExecuteDeleteAsync(ct);
        return TypedResults.NoContent();
    }

    internal static async Task<Results<Ok<List<SubscriptionView>>, ForbidHttpResult>> ListSubscriptions(
        NotificationsDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetUserId() is not { } buyerId)
        {
            return TypedResults.Forbid();
        }

        var items = await db.Subscriptions.AsNoTracking()
            .Where(s => s.BuyerId == buyerId)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new SubscriptionView(s.ItemId, s.CreatedAt))
            .ToListAsync(ct);
        return TypedResults.Ok(items);
    }

    internal static async Task<Results<Ok<PagedResult<NotificationView>>, ForbidHttpResult>> ListNotifications(
        NotificationsDbContext db, ClaimsPrincipal user, CancellationToken ct, int page = 1, int pageSize = DefaultPageSize)
    {
        if (user.GetUserId() is not { } recipientId)
        {
            return TypedResults.Forbid();
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        // Chaque acheteur ne voit que ses propres notifications : le filtre vient du jeton, jamais de la requête
        var query = db.Notifications.AsNoTracking().Where(n => n.RecipientId == recipientId);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new NotificationView(
                n.Id, n.Type, n.ItemId, n.ItemTitle, n.OldPrice, n.NewPrice, n.Currency, n.OccurredAt, n.CreatedAt))
            .ToListAsync(ct);

        return TypedResults.Ok(new PagedResult<NotificationView>(items, page, pageSize, total));
    }
}
