using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.ManagementPractice;
using AnalyticsPracticeDimension = global::EdgIQ.MurimiOS.Domain.AnalyticsDimensionSnapshot.AnalyticsPracticeDimension;
using AnalyticsProjectionRun = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsProjectionRun;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using CropZonePractice = global::EdgIQ.MurimiOS.Domain.ManagementPractice.CropZonePractice;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using PracticeDefinition = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeDefinition;

internal static class ManagementPracticeConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var definition = modelBuilder.Entity<PracticeDefinition>();
        definition.ToTable("practice_definitions", "production");
        context.ConfigureTenantEntity(definition);
        definition.Property(x => x.Category).HasMaxLength(60);
        definition.Property(x => x.Code).HasMaxLength(60);
        definition.Property(x => x.Name).HasMaxLength(160);
        definition.Property(x => x.Description).HasMaxLength(1_000);
        definition.Property(x => x.CreatedBy).HasMaxLength(240);
        definition.HasIndex(x => new { x.TenantId, x.Category, x.Code }).IsUnique();

        var tag = modelBuilder.Entity<CropZonePractice>();
        tag.ToTable("crop_zone_practices", "production");
        context.ConfigureTenantEntity(tag);
        tag.Property(x => x.Category).HasMaxLength(60);
        tag.Property(x => x.PracticeCode).HasMaxLength(60);
        tag.Property(x => x.TaggedBy).HasMaxLength(240);
        tag.Property(x => x.Notes).HasMaxLength(1_000);
        tag.HasIndex(x => new { x.TenantId, x.CropZoneId, x.Category }).IsUnique();
        tag.HasIndex(x => new { x.TenantId, x.FarmId, x.Category, x.PracticeCode });
        tag.HasOne<CropZone>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CropZoneId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        tag.HasOne<Farm>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FarmId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);

        var dimension = modelBuilder.Entity<AnalyticsPracticeDimension>();
        dimension.ToTable("practice_dimensions", "analytics");
        context.ConfigureTenantEntity(dimension);
        dimension.Property(x => x.Category).HasMaxLength(60);
        dimension.Property(x => x.PracticeCode).HasMaxLength(60);
        dimension.Property(x => x.TaxonomyVersion).HasMaxLength(60);
        dimension.HasIndex(x => new { x.TenantId, x.ProjectionRunId, x.CropZoneId, x.Category }).IsUnique();
        dimension.HasIndex(x => new { x.TenantId, x.Category, x.PracticeCode });
        dimension.HasOne<AnalyticsProjectionRun>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ProjectionRunId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        dimension.HasOne<Farm>()
            .WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FarmId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
