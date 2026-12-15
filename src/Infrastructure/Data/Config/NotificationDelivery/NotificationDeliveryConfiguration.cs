using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.NotificationDelivery;
using NotificationDelivery = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDelivery;
using NotificationDeliveryEvent = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDeliveryEvent;

internal static class NotificationDeliveryConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var delivery = modelBuilder.Entity<NotificationDelivery>();
        delivery.ToTable("notification_deliveries", "notifications");
        context.ConfigureTenantEntity(delivery);
        delivery.HasAlternateKey(x => new { x.TenantId, x.Id });
        delivery.Property(x => x.Channel).HasMaxLength(40);
        delivery.Property(x => x.Category).HasMaxLength(120);
        delivery.Property(x => x.TemplateKey).HasMaxLength(120);
        delivery.Property(x => x.RecipientHash).HasMaxLength(64).IsFixedLength();
        delivery.Property(x => x.SubjectType).HasMaxLength(120);
        delivery.Property(x => x.LastError).HasMaxLength(2_000);
        delivery.HasIndex(x => x.OutboxMessageId).IsUnique();
        delivery.HasIndex(x => new { x.TenantId, x.Status, x.RequestedAt });
        delivery.HasIndex(x => new { x.TenantId, x.NotificationId });
        delivery.HasIndex(x => new { x.TenantId, x.SubjectType, x.SubjectId });

        var history = modelBuilder.Entity<NotificationDeliveryEvent>();
        history.ToTable("notification_delivery_events", "notifications");
        context.ConfigureTenantEntity(history);
        history.Property(x => x.Error).HasMaxLength(2_000);
        history.HasIndex(x => new { x.TenantId, x.DeliveryId, x.OccurredAt });
        history.HasOne<NotificationDelivery>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.DeliveryId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
