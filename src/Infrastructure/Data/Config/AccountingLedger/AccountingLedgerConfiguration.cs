using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.AccountingLedger;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;
using AccountingJournalPostingLine = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingLine;
using AccountingJournalPostingTransaction = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingTransaction;
using CostCentre = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentre;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;

/// <summary>Ledger account mappings and journal postings for external accounting connections (task 19).</summary>
internal static class AccountingLedgerConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var mapping = modelBuilder.Entity<AccountingAccountMapping>();
        mapping.ToTable("accounting_account_mappings", "finance");
        context.ConfigureTenantEntity(mapping);
        mapping.Property(x => x.MappingKey).HasMaxLength(120);
        mapping.Property(x => x.Category).HasMaxLength(120);
        mapping.Property(x => x.ExternalAccountId).HasMaxLength(80);
        mapping.Property(x => x.ExternalAccountName).HasMaxLength(240);
        mapping.Property(x => x.ExternalAccountType).HasMaxLength(80);
        mapping.Property(x => x.CreatedBy).HasMaxLength(240);
        mapping.Property(x => x.ChangedBy).HasMaxLength(240);
        mapping.HasIndex(x => new { x.TenantId, x.ConnectionId, x.Kind, x.MappingKey }).IsUnique();
        mapping.HasOne<IntegrationConnection>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ConnectionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        mapping.HasOne<CostCentre>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.CostCentreId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var posting = modelBuilder.Entity<AccountingJournalPosting>();
        posting.ToTable("accounting_journal_postings", "finance");
        context.ConfigureTenantEntity(posting);
        posting.HasAlternateKey(x => new { x.TenantId, x.Id }).HasName("ak_finance_accounting_journal_postings_tenant_id_id");
        posting.Property(x => x.ProviderCode).HasMaxLength(80);
        posting.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        posting.Property(x => x.TotalDebit).HasPrecision(18, 2);
        posting.Property(x => x.JournalNumber).HasMaxLength(AccountingJournalPosting.JournalNumberMaximum);
        posting.Property(x => x.ReversalJournalNumber).HasMaxLength(AccountingJournalPosting.JournalNumberMaximum);
        posting.Property(x => x.PreparedBy).HasMaxLength(240);
        posting.Property(x => x.ApprovedBy).HasMaxLength(240);
        posting.Property(x => x.PostedBy).HasMaxLength(240);
        posting.Property(x => x.ReversedBy).HasMaxLength(240);
        posting.Property(x => x.ExternalJournalId).HasMaxLength(80);
        posting.Property(x => x.ReversalExternalJournalId).HasMaxLength(80);
        posting.Property(x => x.ReversalReason).HasMaxLength(1_000);
        posting.Property(x => x.LastErrorCode).HasMaxLength(80);
        posting.Property(x => x.LastErrorMessage).HasMaxLength(2_000);
        posting.Ignore(x => x.HoldsTransactions);
        posting.HasIndex(x => new { x.TenantId, x.ConnectionId, x.JournalNumber }).IsUnique();
        posting.HasIndex(x => new { x.TenantId, x.ConnectionId, x.FarmId, x.Status });
        posting.HasOne<IntegrationConnection>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.ConnectionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        posting.HasOne<Farm>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FarmId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var line = modelBuilder.Entity<AccountingJournalPostingLine>();
        line.ToTable("accounting_journal_posting_lines", "finance");
        context.ConfigureTenantEntity(line);
        line.Property(x => x.ExternalAccountId).HasMaxLength(80);
        line.Property(x => x.ExternalAccountName).HasMaxLength(240);
        line.Property(x => x.Amount).HasPrecision(18, 2);
        line.Property(x => x.Description).HasMaxLength(1_000);
        line.Property(x => x.Category).HasMaxLength(120);
        line.HasIndex(x => new { x.TenantId, x.PostingId, x.LineNumber }).IsUnique();
        line.HasOne<AccountingJournalPosting>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PostingId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var claim = modelBuilder.Entity<AccountingJournalPostingTransaction>();
        claim.ToTable("accounting_journal_posting_transactions", "finance");
        context.ConfigureTenantEntity(claim);
        claim.Property(x => x.SignedAmount).HasPrecision(18, 2);
        // A finance transaction is held by at most one live journal per connection.
        claim.HasIndex(x => new { x.TenantId, x.ConnectionId, x.TransactionId }).IsUnique().HasFilter("released_at IS NULL");
        claim.HasIndex(x => new { x.TenantId, x.PostingId });
        claim.HasOne<AccountingJournalPosting>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PostingId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        claim.HasOne<FinanceTransaction>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.TransactionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
