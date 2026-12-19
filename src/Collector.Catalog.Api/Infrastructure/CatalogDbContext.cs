using Collector.Catalog.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Collector.Catalog.Api.Infrastructure;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<PriceChange> PriceChanges => Set<PriceChange>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Category>(e =>
        {
            e.HasKey(c => c.Id);
            e.Property(c => c.Slug).HasMaxLength(50);
            e.HasIndex(c => c.Slug).IsUnique();
            e.Property(c => c.Name).HasMaxLength(100);
            e.Property(c => c.ReviewPriceCeiling).HasPrecision(10, 2);
            e.HasData(SeedData.Categories);
        });

        // Les identifiants (UUID v7) sont générés par le domaine : EF Core ne doit pas en déduire
        // qu'une entité dont la clé est renseignée existe déjà en base (sinon UPDATE au lieu d'INSERT).
        modelBuilder.Entity<Item>(e =>
        {
            e.HasKey(i => i.Id);
            e.Property(i => i.Id).ValueGeneratedNever();
            e.Property(i => i.SellerId).HasMaxLength(64);
            e.Property(i => i.SellerPseudonym).HasMaxLength(100);
            e.Property(i => i.Title).HasMaxLength(ItemRules.TitleMaxLength);
            e.Property(i => i.Description).HasMaxLength(ItemRules.DescriptionMaxLength);
            // Montants : numeric(10,2), jamais de flottant
            e.Property(i => i.Price).HasPrecision(10, 2);
            e.Property(i => i.ShippingCost).HasPrecision(10, 2);
            e.Property(i => i.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(i => i.RejectionReason).HasMaxLength(200);
            // Concurrence optimiste sur la colonne système xmin
            e.Property(i => i.Version).IsRowVersion();
            e.Ignore(i => i.SellerNetAmount);

            e.HasOne(i => i.Category).WithMany().HasForeignKey(i => i.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(i => i.PriceHistory).WithOne().HasForeignKey(p => p.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(i => i.PriceHistory).UsePropertyAccessMode(PropertyAccessMode.Field);

            // Requête principale du catalogue : articles publiés par catégorie, les plus récents d'abord
            e.HasIndex(i => new { i.Status, i.CategoryId, i.PublishedAt });
            e.HasIndex(i => i.SellerId);
        });

        modelBuilder.Entity<PriceChange>(e =>
        {
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.OldPrice).HasPrecision(10, 2);
            e.Property(p => p.NewPrice).HasPrecision(10, 2);
            e.HasIndex(p => new { p.ItemId, p.ChangedAt });
        });

        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Type).HasMaxLength(100);
            e.Property(m => m.RoutingKey).HasMaxLength(100);
            e.Property(m => m.Payload).HasColumnType("jsonb");
            // traceparent W3C : 55 caractères (version, trace-id, span-id, options)
            e.Property(m => m.TraceParent).HasMaxLength(55);
            // Index partiel : seuls les messages non publiés sont recherchés par la tâche de publication
            e.HasIndex(m => m.OccurredAt).HasFilter("published_at IS NULL");
        });
    }
}
