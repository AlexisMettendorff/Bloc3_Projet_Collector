using Collector.Notifications.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Collector.Notifications.Api.Infrastructure;

/// <summary>Message déjà traité par un consommateur : garantit l'idempotence (livraison « au moins une fois »).</summary>
public sealed class ProcessedMessage
{
    public Guid MessageId { get; set; }
    public string Consumer { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; set; }
}

public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Subscription>(e =>
        {
            e.HasKey(s => new { s.BuyerId, s.ItemId });
            e.Property(s => s.BuyerId).HasMaxLength(64);
            // Recherche des abonnés d'un article à chaque changement de prix
            e.HasIndex(s => s.ItemId);
        });

        modelBuilder.Entity<Notification>(e =>
        {
            e.Property(n => n.Id).ValueGeneratedNever();
            e.Property(n => n.RecipientId).HasMaxLength(64);
            e.Property(n => n.Type).HasConversion<string>().HasMaxLength(30);
            e.Property(n => n.ItemTitle).HasMaxLength(100);
            e.Property(n => n.OldPrice).HasPrecision(10, 2);
            e.Property(n => n.NewPrice).HasPrecision(10, 2);
            e.Property(n => n.Currency).HasMaxLength(3).IsFixedLength();
            e.HasIndex(n => new { n.RecipientId, n.CreatedAt });
            // Filet de sécurité : jamais deux notifications pour le même message et le même destinataire
            e.HasIndex(n => new { n.SourceMessageId, n.RecipientId }).IsUnique();
        });

        modelBuilder.Entity<ProcessedMessage>(e =>
        {
            e.HasKey(m => new { m.MessageId, m.Consumer });
            e.Property(m => m.Consumer).HasMaxLength(100);
        });
    }
}
