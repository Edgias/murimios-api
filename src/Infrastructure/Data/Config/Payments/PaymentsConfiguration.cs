using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.Payments;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingDiscrepancy = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingDiscrepancy;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using BillingReconciliationRun = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingReconciliationRun;
using DunningCase = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCase;
using DunningStep = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStep;
using PaymentWebhookEvent = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEvent;
using TenantSubscription = global::EdgIQ.MurimiOS.Domain.TenantSubscription.TenantSubscription;

/// <summary>Task 18 tables in the <c>saas</c> schema of the control database.</summary>
internal static class PaymentsConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var webhookEvent = modelBuilder.Entity<PaymentWebhookEvent>();
        webhookEvent.ToTable("payment_webhook_events", "saas");
        context.ConfigureTenantEntity(webhookEvent);
        webhookEvent.Property(x => x.Provider).HasMaxLength(40);
        webhookEvent.Property(x => x.ProviderEventId).HasMaxLength(200);
        webhookEvent.Property(x => x.ProviderEventType).HasMaxLength(120);
        webhookEvent.Property(x => x.PayloadJson).HasColumnType("jsonb");
        webhookEvent.Property(x => x.Outcome).HasMaxLength(1_000);
        // Global on purpose: a provider event id is processed once, whichever tenant it resolves to.
        webhookEvent.HasIndex(x => new { x.Provider, x.ProviderEventId }).IsUnique();
        webhookEvent.HasIndex(x => new { x.TenantId, x.Status, x.ReceivedAt });

        var dunningCase = modelBuilder.Entity<DunningCase>();
        dunningCase.ToTable("dunning_cases", "saas");
        context.ConfigureTenantEntity(dunningCase);
        dunningCase.HasAlternateKey(x => new { x.TenantId, x.Id }).HasName("ak_saas_dunning_cases_tenant_id_id");
        dunningCase.Property(x => x.ClosedReason).HasMaxLength(1_000);
        dunningCase.HasIndex(x => new { x.TenantId, x.InvoiceId }).IsUnique().HasFilter("status = 1");
        dunningCase.HasIndex(x => new { x.Status, x.NextActionAt });
        dunningCase.HasOne<BillingInvoice>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        dunningCase.HasOne<TenantSubscription>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SubscriptionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        dunningCase.HasOne<BillingAccount>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.BillingAccountId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var step = modelBuilder.Entity<DunningStep>();
        step.ToTable("dunning_steps", "saas");
        context.ConfigureTenantEntity(step);
        step.Property(x => x.Detail).HasMaxLength(1_000);
        step.HasIndex(x => new { x.TenantId, x.CaseId, x.OccurredAt });
        step.HasOne<DunningCase>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CaseId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var run = modelBuilder.Entity<BillingReconciliationRun>();
        run.ToTable("billing_reconciliation_runs", "saas");
        context.ConfigureTenantEntity(run);
        run.HasAlternateKey(x => new { x.TenantId, x.Id }).HasName("ak_saas_billing_reconciliation_runs_tenant_id_id");
        run.Property(x => x.Provider).HasMaxLength(40);
        run.Property(x => x.Error).HasMaxLength(2_000);
        run.HasIndex(x => new { x.TenantId, x.Provider, x.RunDate }).IsUnique();

        var discrepancy = modelBuilder.Entity<BillingDiscrepancy>();
        discrepancy.ToTable("billing_discrepancies", "saas");
        context.ConfigureTenantEntity(discrepancy);
        discrepancy.Property(x => x.ProviderReference).HasMaxLength(200);
        discrepancy.Property(x => x.LocalValue).HasMaxLength(400);
        discrepancy.Property(x => x.ProviderValue).HasMaxLength(400);
        discrepancy.HasIndex(x => new { x.TenantId, x.RunId });
        discrepancy.HasOne<BillingReconciliationRun>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.RunId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
