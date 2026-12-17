namespace EdgIQ.MurimiOS.Domain.AccountingLedger;

/// <summary>What a ledger account mapping keys on.</summary>
public enum AccountingMappingKind
{
    /// <summary>A finance transaction category, for amounts not allocated to a mapped cost centre.</summary>
    Category = 1,
    /// <summary>A cost centre; its allocated amounts post to the mapped account and take precedence over the category.</summary>
    CostCentre = 2,
    /// <summary>The balancing account (for example accounts payable or a clearing account) for the other side of each journal.</summary>
    Clearing = 3
}
