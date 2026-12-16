using Microsoft.EntityFrameworkCore;
namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.EnterpriseConsolidationRun;
using EnterpriseConsolidationRun = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseConsolidationRun;
using EnterpriseTranslationDifference = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseTranslationDifference;
internal static class EnterpriseTranslationDifferenceConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var difference = modelBuilder.Entity<EnterpriseTranslationDifference>();

        difference.ToTable("consolidation_translation_differences", "finance");

        context.ConfigureTenantEntity(difference);

        difference.Property(x => x.IntercompanyReference).HasMaxLength(160);

        difference.Property(x => x.Amount).HasPrecision(28, 2);

        difference.HasIndex(x => new { x.TenantId, x.ConsolidationRunId, x.EliminationEntryId }).IsUnique();

        difference.HasOne<EnterpriseConsolidationRun>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ConsolidationRunId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
