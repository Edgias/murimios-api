namespace EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;
using AccountingJournalPostingLine = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingLine;
using AccountingJournalPostingStatus = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingStatus;
using AccountingJournalSide = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalSide;
using AccountingMappingKind = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingMappingKind;

public sealed record LedgerAccountResponse(string Id, string Name, string? Number, string Classification,
    string AccountType, string? Currency, bool Active);

public sealed record AccountMappingResponse(Guid Id, Guid ConnectionId, AccountingMappingKind Kind, Guid? CostCentreId,
    string? Category, string ExternalAccountId, string ExternalAccountName, string? ExternalAccountType,
    DateTimeOffset ChangedAt, string ChangedBy, uint Version)
{
    public static AccountMappingResponse From(AccountingAccountMapping x) => new(x.Id, x.ConnectionId, x.Kind, x.CostCentreId,
        x.Category, x.ExternalAccountId, x.ExternalAccountName, x.ExternalAccountType, x.ChangedAt, x.ChangedBy, x.Version);
}

public sealed record JournalPostingLineResponse(int LineNumber, string ExternalAccountId, string ExternalAccountName,
    AccountingJournalSide Side, decimal Amount, string Description, AccountingMappingKind Source, Guid? CostCentreId, string? Category);

public sealed record JournalPostingResponse(Guid Id, Guid ConnectionId, Guid FarmId, string ProviderCode,
    DateOnly PeriodStart, DateOnly PeriodEnd, string Currency, decimal TotalDebit, int TransactionCount,
    string JournalNumber, AccountingJournalPostingStatus Status, DateTimeOffset PreparedAt, string PreparedBy,
    DateTimeOffset? ApprovedAt, string? ApprovedBy, DateTimeOffset? PostedAt, string? PostedBy, string? ExternalJournalId,
    string ReversalJournalNumber, DateTimeOffset? ReversedAt, string? ReversedBy, string? ReversalReason,
    string? ReversalExternalJournalId, string? LastErrorCode, string? LastErrorMessage,
    IReadOnlyList<JournalPostingLineResponse> Lines, uint Version)
{
    public static JournalPostingResponse From(AccountingJournalPosting x, IEnumerable<AccountingJournalPostingLine> lines) => new(
        x.Id, x.ConnectionId, x.FarmId, x.ProviderCode, x.PeriodStart, x.PeriodEnd, x.Currency, x.TotalDebit, x.TransactionCount,
        x.JournalNumber, x.Status, x.PreparedAt, x.PreparedBy, x.ApprovedAt, x.ApprovedBy, x.PostedAt, x.PostedBy,
        x.ExternalJournalId, x.ReversalJournalNumber, x.ReversedAt, x.ReversedBy, x.ReversalReason, x.ReversalExternalJournalId,
        x.LastErrorCode, x.LastErrorMessage,
        lines.OrderBy(l => l.LineNumber).Select(l => new JournalPostingLineResponse(l.LineNumber, l.ExternalAccountId,
            l.ExternalAccountName, l.Side, l.Amount, l.Description, l.Source, l.CostCentreId, l.Category)).ToArray(), x.Version);
}
