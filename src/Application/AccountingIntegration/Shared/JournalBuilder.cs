namespace EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingJournalSide = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalSide;
using AccountingMappingKind = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingMappingKind;
using CostAllocation = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.CostAllocation;
using CostCentre = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentre;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;

public sealed record JournalLinePlan(string AccountId, string AccountName, AccountingJournalSide Side, decimal Amount,
    string Description, AccountingMappingKind Source, Guid? CostCentreId, string? Category);

public sealed record UnmappedCostCentre(Guid Id, string Code, string Name);

public sealed record JournalPlan(IReadOnlyList<JournalLinePlan> Lines, decimal TotalDebit,
    IReadOnlyList<UnmappedCostCentre> UnmappedCostCentres, IReadOnlyList<string> UnmappedCategories, bool ClearingAccountMissing)
{
    public bool IsComplete => UnmappedCostCentres.Count == 0 && UnmappedCategories.Count == 0 && !ClearingAccountMissing;
}

/// <summary>
/// Builds a balanced production-cost journal from finance transactions. Each transaction's cost-centre
/// allocations post to the cost centre's mapped account; whatever is not allocated to a mapped cost centre
/// posts to the account mapped for its category. Amounts are netted per account (reversals are negative),
/// so a net debit becomes a debit line and a net credit a credit line, and the clearing account takes the
/// balancing side. Anything without a mapping is reported and blocks the journal.
/// </summary>
public static class JournalBuilder
{
    public static JournalPlan Build(IReadOnlyCollection<FinanceTransaction> transactions, IReadOnlyCollection<CostAllocation> allocations,
        IReadOnlyCollection<AccountingAccountMapping> mappings, IReadOnlyDictionary<Guid, CostCentre> costCentres, string memoPrefix)
    {
        var byCentre = mappings.Where(x => x.Kind == AccountingMappingKind.CostCentre && x.CostCentreId is not null)
            .ToDictionary(x => x.CostCentreId!.Value);
        var byCategory = mappings.Where(x => x.Kind == AccountingMappingKind.Category && x.Category is not null)
            .ToDictionary(x => x.Category!, StringComparer.Ordinal);
        AccountingAccountMapping? clearing = mappings.FirstOrDefault(x => x.Kind == AccountingMappingKind.Clearing);
        ILookup<Guid, CostAllocation> allocationsByTransaction = allocations.ToLookup(x => x.TransactionId);

        var buckets = new Dictionary<(AccountingMappingKind Kind, string Key), Bucket>();
        var unmappedCentres = new Dictionary<Guid, UnmappedCostCentre>();
        var unmappedCategories = new SortedSet<string>(StringComparer.Ordinal);
        foreach (FinanceTransaction transaction in transactions)
        {
            decimal sign = transaction.SignedAmount < 0 ? -1m : 1m;
            // A reversal normally has no allocations of its own; it reverses the original's.
            IEnumerable<CostAllocation> own = allocationsByTransaction[transaction.Id];
            CostAllocation[] split = (own.Any() ? own : transaction.ReversalOfId is { } original ? allocationsByTransaction[original] : []).ToArray();
            decimal allocated = 0m; decimal toCategory = 0m; var fallbackCentres = new List<Guid>();
            foreach (CostAllocation allocation in split)
            {
                decimal amount = Math.Min(allocation.Amount, transaction.Amount - allocated);
                if (amount <= 0) break;
                allocated += amount;
                if (byCentre.TryGetValue(allocation.CostCentreId, out AccountingAccountMapping? centreMapping))
                {
                    Add(buckets, AccountingMappingKind.CostCentre, allocation.CostCentreId.ToString("N"), centreMapping, sign * amount,
                        allocation.CostCentreId, null, Describe(costCentres, allocation.CostCentreId));
                }
                else { toCategory += amount; fallbackCentres.Add(allocation.CostCentreId); }
            }
            toCategory += transaction.Amount - allocated;
            if (toCategory <= 0) continue;
            string category = AccountingAccountMapping.NormalizeCategory(transaction.Category);
            if (byCategory.TryGetValue(category, out AccountingAccountMapping? categoryMapping))
            {
                Add(buckets, AccountingMappingKind.Category, category, categoryMapping, sign * toCategory, null, transaction.Category.Trim(), transaction.Category.Trim());
                continue;
            }
            unmappedCategories.Add(category);
            foreach (Guid centreId in fallbackCentres)
                if (costCentres.TryGetValue(centreId, out CostCentre? centre)) unmappedCentres.TryAdd(centreId, new UnmappedCostCentre(centre.Id, centre.Code, centre.Name));
        }

        bool clearingMissing = clearing is null;
        var lines = new List<JournalLinePlan>();
        if (unmappedCategories.Count == 0 && !clearingMissing)
        {
            foreach (Bucket bucket in buckets.Values.Where(x => x.Net != 0).OrderBy(x => x.Kind).ThenBy(x => x.Description, StringComparer.Ordinal))
                lines.Add(new JournalLinePlan(bucket.Mapping.ExternalAccountId, bucket.Mapping.ExternalAccountName,
                    bucket.Net > 0 ? AccountingJournalSide.Debit : AccountingJournalSide.Credit, Math.Abs(bucket.Net),
                    $"{memoPrefix}: {bucket.Description}", bucket.Kind, bucket.CostCentreId, bucket.Category));
            decimal net = buckets.Values.Sum(x => x.Net);
            if (net != 0)
                lines.Add(new JournalLinePlan(clearing!.ExternalAccountId, clearing.ExternalAccountName,
                    net > 0 ? AccountingJournalSide.Credit : AccountingJournalSide.Debit, Math.Abs(net),
                    $"{memoPrefix}: balancing entry", AccountingMappingKind.Clearing, null, null));
        }
        decimal totalDebit = lines.Where(x => x.Side == AccountingJournalSide.Debit).Sum(x => x.Amount);
        return new JournalPlan(lines, totalDebit, unmappedCentres.Values.OrderBy(x => x.Code, StringComparer.Ordinal).ToArray(),
            unmappedCategories.ToArray(), clearingMissing);
    }

    private static void Add(Dictionary<(AccountingMappingKind, string), Bucket> buckets, AccountingMappingKind kind, string key,
        AccountingAccountMapping mapping, decimal amount, Guid? costCentreId, string? category, string description)
    {
        if (!buckets.TryGetValue((kind, key), out Bucket? bucket))
            buckets[(kind, key)] = bucket = new Bucket(kind, mapping, costCentreId, category, description);
        bucket.Net += amount;
    }

    private static string Describe(IReadOnlyDictionary<Guid, CostCentre> centres, Guid id) =>
        centres.TryGetValue(id, out CostCentre? centre) ? $"{centre.Code} {centre.Name}" : $"cost centre {id:N}";

    private sealed class Bucket(AccountingMappingKind kind, AccountingAccountMapping mapping, Guid? costCentreId, string? category, string description)
    {
        public AccountingMappingKind Kind { get; } = kind;
        public AccountingAccountMapping Mapping { get; } = mapping;
        public Guid? CostCentreId { get; } = costCentreId;
        public string? Category { get; } = category;
        public string Description { get; } = description;
        public decimal Net { get; set; }
    }
}
