using Microsoft.EntityFrameworkCore;
namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.EnterpriseConsolidationRun;
using EnterpriseConsolidationRun = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseConsolidationRun;
using EnterpriseCurrencyTranslation = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.EnterpriseCurrencyTranslation;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;
internal static class EnterpriseCurrencyTranslationConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var translation = modelBuilder.Entity<EnterpriseCurrencyTranslation>();

        translation.ToTable("consolidation_currency_translations", "finance");

        context.ConfigureTenantEntity(translation);

        translation.Property(x => x.SourceCurrency).HasMaxLength(3).IsFixedLength();

        translation.Property(x => x.PresentationCurrency).HasMaxLength(3).IsFixedLength();

        translation.Property(x => x.OriginalAmount).HasPrecision(18, 2);

        translation.Property(x => x.Rate).HasPrecision(28, ExchangeRate.RateScale);

        translation.Property(x => x.TranslatedAmount).HasPrecision(28, 2);

        translation.HasIndex(x => new { x.TenantId, x.ConsolidationRunId, x.FinanceTransactionId }).IsUnique();

        translation.HasOne<EnterpriseConsolidationRun>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ConsolidationRunId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        translation.HasOne<FinanceTransaction>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FinanceTransactionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        translation.HasOne<ExchangeRate>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ExchangeRateId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
