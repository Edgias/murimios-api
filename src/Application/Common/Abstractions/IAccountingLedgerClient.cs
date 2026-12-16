namespace EdgIQ.MurimiOS.Application.Common.Abstractions;
using AccountingJournalSide = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalSide;

/// <summary>
/// Outbound port to an external accounting ledger (QuickBooks Online first). Provider specifics such as
/// URLs, query syntax, object shapes and the company id stay inside the implementation, so another product
/// (Xero, Sage) registers a second implementation with its own provider code. Failures are raised as
/// <see cref="ProviderAdapterException"/> with a stable code and a retriable flag.
/// </summary>
public interface IAccountingLedgerClient
{
    string ProviderCode { get; }
    Task<AccountingCompanyProfile> GetCompanyAsync(AccountingLedgerSession session, CancellationToken cancellationToken);
    Task<IReadOnlyList<AccountingLedgerAccount>> ListAccountsAsync(AccountingLedgerSession session, CancellationToken cancellationToken);
    /// <summary>Finds a journal by its document number; used as the idempotency check before every create.</summary>
    Task<AccountingJournalReceipt?> FindJournalAsync(AccountingLedgerSession session, string journalNumber, CancellationToken cancellationToken);
    Task<AccountingJournalReceipt> CreateJournalAsync(AccountingLedgerSession session, AccountingJournalDraft draft, CancellationToken cancellationToken);
}

/// <summary>An authorised call context: the access token never leaves the adapter's request headers or logs.</summary>
public sealed record AccountingLedgerSession(Guid ConnectionId, string AccessToken, string ConnectionConfigurationJson)
{
    public override string ToString() => $"AccountingLedgerSession {{ ConnectionId = {ConnectionId} }}";
}

public sealed record AccountingCompanyProfile(string CompanyName, string HomeCurrency, bool MultiCurrencyEnabled);

public sealed record AccountingLedgerAccount(string Id, string Name, string? Number, string Classification,
    string AccountType, string? Currency, bool Active);

public sealed record AccountingJournalDraft(string JournalNumber, string IdempotencyKey, DateOnly TransactionDate,
    string Currency, bool SendCurrency, string Memo, IReadOnlyList<AccountingJournalLineDraft> Lines);

public sealed record AccountingJournalLineDraft(string AccountId, AccountingJournalSide Side, decimal Amount, string Description);

public sealed record AccountingJournalReceipt(string ExternalId, string JournalNumber, decimal TotalAmount, string? Currency);

