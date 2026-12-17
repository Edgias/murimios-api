using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.IntegrationConnection;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using ProviderEntityLink = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.ProviderEntityLink;

internal static class ProviderEntityLinkConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var link = modelBuilder.Entity<ProviderEntityLink>();
        link.ToTable("provider_entity_links", "integrations");
        context.ConfigureTenantEntity(link);
        link.Property(x => x.ResourceType).HasMaxLength(60);
        link.Property(x => x.ExternalId).HasMaxLength(240);
        link.Property(x => x.LocalEntityType).HasMaxLength(120);
        link.Property(x => x.ContentSha256).HasMaxLength(64).IsFixedLength();
        link.HasIndex(x => new { x.TenantId, x.ConnectionId, x.ResourceType, x.ExternalId }).IsUnique();
        link.HasIndex(x => new { x.TenantId, x.LocalEntityType, x.LocalEntityId });
        link.HasOne<IntegrationConnection>().WithMany().HasForeignKey(x => new { x.TenantId, x.ConnectionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
