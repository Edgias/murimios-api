using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.AccountingLedger;

/// <summary>
/// A journal built from MurimiOS finance transactions for one farm, currency and period, to be posted to
/// an external ledger. It is prepared, then explicitly approved, then pushed; a posted journal is undone
/// only by pushing a reversing journal, never by deleting it in the ledger.
/// </summary>
public sealed class AccountingJournalPosting : TenantEntity
{
    public const int JournalNumberMaximum = 21;

    private AccountingJournalPosting() { }

    public AccountingJournalPosting(Guid id, Guid connectionId, Guid farmId, string providerCode,
        DateOnly periodStart, DateOnly periodEnd, string currency, decimal totalDebit, int transactionCount,
        DateTimeOffset preparedAt, string preparedBy) : base(id)
    {
        if (connectionId == Guid.Empty || farmId == Guid.Empty) throw new ArgumentException("A connection and farm are required.");
        if (periodEnd < periodStart) throw new ArgumentException("The period end cannot precede its start.");
        if (totalDebit <= 0 || transactionCount <= 0) throw new ArgumentException("A journal needs a positive total and at least one transaction.");
        ConnectionId = connectionId; FarmId = farmId;
        ProviderCode = Required(providerCode, nameof(providerCode), 80).ToLowerInvariant();
        PeriodStart = periodStart; PeriodEnd = periodEnd; Currency = new CurrencyCode(currency).Value;
        TotalDebit = decimal.Round(totalDebit, 2, MidpointRounding.AwayFromZero); TransactionCount = transactionCount;
        JournalNumber = NumberFor("MOS", id); ReversalJournalNumber = NumberFor("MOR", id);
        Status = AccountingJournalPostingStatus.Prepared;
        PreparedAt = preparedAt.ToUniversalTime(); PreparedBy = Required(preparedBy, nameof(preparedBy), 240);
    }

    public Guid ConnectionId { get; private set; }
    public Guid FarmId { get; private set; }
    public string ProviderCode { get; private set; } = string.Empty;
    public DateOnly PeriodStart { get; private set; }
    public DateOnly PeriodEnd { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public decimal TotalDebit { get; private set; }
    public int TransactionCount { get; private set; }
    /// <summary>The ledger document number; it is the idempotency key checked in the ledger before every create.</summary>
    public string JournalNumber { get; private set; } = string.Empty;
    public string ReversalJournalNumber { get; private set; } = string.Empty;
    public AccountingJournalPostingStatus Status { get; private set; }
    public DateTimeOffset PreparedAt { get; private set; }
    public string PreparedBy { get; private set; } = string.Empty;
    public DateTimeOffset? ApprovedAt { get; private set; }
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset? PostedAt { get; private set; }
    public string? PostedBy { get; private set; }
    public string? ExternalJournalId { get; private set; }
    public DateTimeOffset? ReversedAt { get; private set; }
    public string? ReversedBy { get; private set; }
    public string? ReversalReason { get; private set; }
    public string? ReversalExternalJournalId { get; private set; }
    public DateTimeOffset? DiscardedAt { get; private set; }
    public string? LastErrorCode { get; private set; }
    public string? LastErrorMessage { get; private set; }

    public bool HoldsTransactions => Status is AccountingJournalPostingStatus.Prepared
        or AccountingJournalPostingStatus.Approved or AccountingJournalPostingStatus.Posted;

    public void Approve(DateTimeOffset at, string actor)
    {
        if (Status != AccountingJournalPostingStatus.Prepared) throw new InvalidOperationException("Only a prepared journal can be approved.");
        Status = AccountingJournalPostingStatus.Approved; ApprovedAt = at.ToUniversalTime(); ApprovedBy = Required(actor, nameof(actor), 240);
    }

    public void MarkPosted(string externalJournalId, DateTimeOffset at, string actor)
    {
        if (Status != AccountingJournalPostingStatus.Approved) throw new InvalidOperationException("Only an approved journal can be posted.");
        ExternalJournalId = Required(externalJournalId, nameof(externalJournalId), 80);
        Status = AccountingJournalPostingStatus.Posted; PostedAt = at.ToUniversalTime(); PostedBy = Required(actor, nameof(actor), 240);
        LastErrorCode = null; LastErrorMessage = null;
    }

    public void MarkReversed(string externalJournalId, string reason, DateTimeOffset at, string actor)
    {
        if (Status != AccountingJournalPostingStatus.Posted) throw new InvalidOperationException("Only a posted journal can be reversed.");
        ReversalExternalJournalId = Required(externalJournalId, nameof(externalJournalId), 80);
        ReversalReason = Required(reason, nameof(reason), 1_000);
        Status = AccountingJournalPostingStatus.Reversed; ReversedAt = at.ToUniversalTime(); ReversedBy = Required(actor, nameof(actor), 240);
        LastErrorCode = null; LastErrorMessage = null;
    }

    /// <summary>A journal that was never pushed is discarded when a new one is prepared for the same scope.</summary>
    public void Discard(DateTimeOffset at)
    {
        if (Status is not (AccountingJournalPostingStatus.Prepared or AccountingJournalPostingStatus.Approved))
            throw new InvalidOperationException("Only a journal that was not pushed can be discarded.");
        Status = AccountingJournalPostingStatus.Discarded; DiscardedAt = at.ToUniversalTime();
    }

    public void RecordFailure(string code, string message)
    {
        LastErrorCode = Required(code, nameof(code), 80);
        string text = message?.Trim() ?? string.Empty;
        LastErrorMessage = Required(text.Length > 2_000 ? text[..2_000] : text, nameof(message), 2_000);
    }

    /// <summary>A short, stable ledger number: prefix plus the first 64 bits of the posting id (QuickBooks allows 21 characters).</summary>
    public static string NumberFor(string prefix, Guid id) => $"{prefix}-{id:N}"[..(prefix.Length + 17)].ToUpperInvariant();

    private static string Required(string? value, string parameter, int maximum)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximum)
            throw new ArgumentException($"{parameter} is required and cannot exceed {maximum} characters.", parameter);
        return result;
    }
}
