using Collector.Catalog.Api.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Collector.Catalog.Api.Features.Categories;

public sealed record CategoryView(string Slug, string Name);

public static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/categories", async Task<Ok<List<CategoryView>>> (CatalogDbContext db, CancellationToken ct) =>
                TypedResults.Ok(await db.Categories.AsNoTracking()
                    .OrderBy(c => c.Name)
                    .Select(c => new CategoryView(c.Slug, c.Name))
                    .ToListAsync(ct)))
            .AllowAnonymous()
            .WithTags("Catégories")
            .WithName("ListCategories")
            .WithSummary("US-01 — Lister les catégories");

        return app;
    }
}
