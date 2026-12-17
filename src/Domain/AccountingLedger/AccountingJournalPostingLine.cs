using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.AccountingLedger;

public sealed class AccountingJournalPostingLine : TenantEntity
{
    private AccountingJournalPostingLine() { }

    public AccountingJournalPostingLine(Guid id, Guid postingId, int lineNumber, string externalAccountId,
        string externalAccountName, AccountingJournalSide side, decimal amount, string description,
        AccountingMappingKind source, Guid? costCentreId, string? category) : base(id)
    {
        if (postingId == Guid.Empty || costCentreId == Guid.Empty) throw new ArgumentException("A posting is required and an optional cost centre must be non-empty.");
        if (lineNumber <= 0 || amount <= 0) throw new ArgumentException("Line numbers and amounts must be positive.");
        if (!Enum.IsDefined(side) || !Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(side));
        PostingId = postingId; LineNumber = lineNumber;
        ExternalAccountId = Required(externalAccountId, nameof(externalAccountId), 80);
        ExternalAccountName = Required(externalAccountName, nameof(externalAccountName), 240);
        Side = side; Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        Description = Required(description, nameof(description), 1_000);
        Source = source; CostCentreId = costCentreId;
        string? text = category?.Trim(); if (text?.Length > 120) throw new ArgumentException("Category cannot exceed 120 characters.");
        Category = string.IsNullOrEmpty(text) ? null : text;
    }

    public Guid PostingId { get; private set; }
    public int LineNumber { get; private set; }
    public string ExternalAccountId { get; private set; } = string.Empty;
    public string ExternalAccountName { get; private set; } = string.Empty;
    public AccountingJournalSide Side { get; private set; }
    public decimal Amount { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public AccountingMappingKind Source { get; private set; }
    public Guid? CostCentreId { get; private set; }
    public string? Category { get; private set; }

    private static string Required(string? value, string parameter, int maximum)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximum)
            throw new ArgumentException($"{parameter} is required and cannot exceed {maximum} characters.", parameter);
        return result;
    }
}
