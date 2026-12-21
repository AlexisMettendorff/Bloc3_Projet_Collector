using Collector.Catalog.Api.Domain;

namespace Collector.Catalog.Api.Infrastructure;

/// <summary>
/// Catégories initiales. En v1, elles sont créées par l'administrateur via le back-office (EF-04) ;
/// le POC les initialise par migration.
/// </summary>
public static class SeedData
{
    public static readonly Category Baskets =
        new(Guid.Parse("0193e5a0-0000-7000-8000-000000000001"), "baskets", "Baskets en édition limitée", 3_000m);

    public static readonly Category Figurines =
        new(Guid.Parse("0193e5a0-0000-7000-8000-000000000002"), "figurines", "Figurines", 5_000m);

    public static readonly Category Posters =
        new(Guid.Parse("0193e5a0-0000-7000-8000-000000000003"), "posters", "Posters dédicacés", 2_000m);

    public static readonly Category VideoCassettes =
        new(Guid.Parse("0193e5a0-0000-7000-8000-000000000004"), "cassettes-video", "Cassettes vidéo", 1_000m);

    public static Category[] Categories => [Baskets, Figurines, Posters, VideoCassettes];
}
