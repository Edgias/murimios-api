using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun;

/// <summary>
/// The part of an intercompany difference caused only by translating the two sides at the rates of
/// their own transaction dates. The elimination entry keeps the difference measured at one common
/// rate date; this line reports the rest, so seller revenue minus buyer expense equals the entry's
/// difference plus this amount.
/// </summary>
public sealed class EnterpriseTranslationDifference : TenantEntity
{
    private EnterpriseTranslationDifference() { }

    public EnterpriseTranslationDifference(Guid id, Guid consolidationRunId, Guid eliminationEntryId,
        string intercompanyReference, DateOnly commonRateDate, decimal amount) : base(id)
    {
        if (consolidationRunId == Guid.Empty || eliminationEntryId == Guid.Empty)
            throw new ArgumentException("The run and elimination entry are required.");
        if (amount == 0) throw new ArgumentOutOfRangeException(nameof(amount), "Only non-zero translation differences are recorded.");
        string reference = intercompanyReference?.Trim() ?? string.Empty;
        if (reference.Length is 0 or > 160) throw new ArgumentException("An intercompany reference is required.", nameof(intercompanyReference));
        ConsolidationRunId = consolidationRunId; EliminationEntryId = eliminationEntryId;
        IntercompanyReference = reference.ToUpperInvariant(); CommonRateDate = commonRateDate; Amount = amount;
    }

    public Guid ConsolidationRunId { get; private set; }
    public Guid EliminationEntryId { get; private set; }
    public string IntercompanyReference { get; private set; } = string.Empty;
    public DateOnly CommonRateDate { get; private set; }
    public decimal Amount { get; private set; }
}
