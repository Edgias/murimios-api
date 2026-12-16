using Microsoft.EntityFrameworkCore;
namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.ExchangeRate;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;
internal static class ExchangeRateConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var rate = modelBuilder.Entity<ExchangeRate>();

        rate.ToTable("exchange_rates", "finance");

        context.ConfigureTenantEntity(rate);

        rate.HasAlternateKey(x => new { x.TenantId, x.Id }).HasName("ak_finance_exchange_rates_tenant_id_id");

        rate.Property(x => x.BaseCurrency).HasMaxLength(3).IsFixedLength();

        rate.Property(x => x.QuoteCurrency).HasMaxLength(3).IsFixedLength();

        rate.Property(x => x.Rate).HasPrecision(28, ExchangeRate.RateScale);

        rate.Property(x => x.Source).HasMaxLength(160);

        rate.Property(x => x.RecordedBy).HasMaxLength(240);

        rate.Property(x => x.CorrectionReason).HasMaxLength(2_000);

        rate.Ignore(x => x.IsCurrent);

        rate.HasIndex(x => new { x.TenantId, x.BaseCurrency, x.QuoteCurrency, x.EffectiveDate });

        rate.HasIndex(x => new { x.TenantId, x.SupersedesId }).IsUnique().HasFilter("supersedes_id IS NOT NULL");

        rate.HasOne<ExchangeRate>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SupersedesId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
