using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using ConsolidationEntryStatus = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.ConsolidationEntryStatus;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;
using IntercompanyEliminationRule = global::EdgIQ.MurimiOS.Domain.IntercompanyEliminationRule.IntercompanyEliminationRule;
using LegalCompany = global::EdgIQ.MurimiOS.Domain.LegalCompany.LegalCompany;
using OrganisationNode = global::EdgIQ.MurimiOS.Domain.OrganisationNode.OrganisationNode;
using OrganisationNodeType = global::EdgIQ.MurimiOS.Domain.OrganisationNode.OrganisationNodeType;

public sealed class CurrencyTranslationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-09-02T10:00:00Z");
    private static readonly DateTimeOffset PeriodStart = DateTimeOffset.Parse("2026-09-01T00:00:00Z");
    private static readonly DateTimeOffset PeriodEnd = DateTimeOffset.Parse("2026-10-01T00:00:00Z");

    [Fact]
    public async Task Single_currency_run_is_unchanged_and_keeps_its_original_source_digest()
    {
        await using Scope scope = await Scope.CreateAsync();
        FinanceTransaction sale = scope.Transaction(scope.SellerFarmId, FinanceEntryType.Revenue, 100m, "USD", Now, scope.BuyerCompanyId, "IC-001");
        FinanceTransaction purchase = scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 98m, "USD", Now, scope.SellerCompanyId, "IC-001");
        IntercompanyEliminationRule rule = scope.Rule();
        await scope.Db.SaveChangesAsync();

        EnterpriseConsolidationBuild result = await scope.BuildAsync("USD");

        Assert.Equal(98m, result.Run.EliminatedRevenue);
        Assert.Equal(2m, result.Run.ConsolidatedRevenue);
        Assert.Equal(0m, result.Run.ConsolidatedExpenses);
        Assert.Equal(ConsolidationEntryStatus.Exception, Assert.Single(result.Entries).Status);
        Assert.Equal(2m, result.Entries[0].Difference);
        Assert.Empty(result.Translations);
        Assert.Empty(result.TranslationDifferences);

        // The digest is computed exactly as it was before currency translation existed.
        LegalCompany[] companies = await scope.Db.LegalCompanies.AsNoTracking().ToArrayAsync();
        FinanceTransaction[] transactions = await scope.Db.FinanceTransactions.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        string source = JsonSerializer.Serialize(new
        {
            organisationNodeId = scope.RootId, periodStart = PeriodStart, periodEnd = PeriodEnd, currency = "USD",
            companies = companies.Select(x => new { x.Id, x.Version }).OrderBy(x => x.Id),
            rules = new[] { rule }.Select(x => new { x.Id, x.RuleVersion, x.Version }).OrderBy(x => x.Id),
            transactions = transactions.Select(x => new { x.Id, x.Version, x.Amount, x.EntryType, x.ReversalOfId,
                x.CounterpartyLegalCompanyId, x.IntercompanyReference }).OrderBy(x => x.Id)
        });
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant(), result.Run.SourceSha256);
        Assert.NotEqual(sale.Id, purchase.Id);
    }

    [Fact]
    public async Task Foreign_currency_transactions_are_translated_at_a_recorded_rate()
    {
        await using Scope scope = await Scope.CreateAsync();
        scope.Transaction(scope.SellerFarmId, FinanceEntryType.Revenue, 500m, "USD", Now);
        FinanceTransaction zar = scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 1850m, "ZAR", Now);
        ExchangeRate rate = scope.Rate("ZAR", "USD", 0.054m, new DateOnly(2026, 9, 1));
        await scope.Db.SaveChangesAsync();

        EnterpriseConsolidationBuild result = await scope.BuildAsync("USD");

        Assert.Equal(500m, result.Run.GrossRevenue);
        Assert.Equal(99.90m, result.Run.GrossExpenses);
        Assert.Equal(2, result.Run.SourceTransactionCount);
        var line = Assert.Single(result.Translations);
        Assert.Equal(zar.Id, line.FinanceTransactionId);
        Assert.Equal("ZAR", line.SourceCurrency);
        Assert.Equal(1850m, line.OriginalAmount);
        Assert.Equal(0.054m, line.Rate);
        Assert.Equal(rate.Id, line.ExchangeRateId);
        Assert.Equal(99.90m, line.TranslatedAmount);
    }

    [Fact]
    public async Task Missing_rate_fails_the_run_naming_the_pair_and_date()
    {
        await using Scope scope = await Scope.CreateAsync();
        scope.Transaction(scope.SellerFarmId, FinanceEntryType.Revenue, 500m, "USD", Now);
        scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 1850m, "ZAR", Now);
        scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 20m, "BWP", Now.AddDays(3));
        scope.Rate("ZAR", "USD", 0.054m, new DateOnly(2026, 9, 3)); // effective only after the ZAR transaction
        await scope.Db.SaveChangesAsync();

        MissingExchangeRateException error = await Assert.ThrowsAsync<MissingExchangeRateException>(() => scope.BuildAsync("USD"));

        Assert.Equal(
            [new MissingExchangeRate("BWP", "USD", new DateOnly(2026, 9, 5)), new MissingExchangeRate("ZAR", "USD", new DateOnly(2026, 9, 2))],
            error.Missing);
        Assert.Contains("ZAR/USD on 2026-09-02", error.Message);
    }

    [Fact]
    public async Task Rate_selection_uses_the_latest_current_rate_effective_on_or_before_the_transaction_date()
    {
        await using Scope scope = await Scope.CreateAsync();
        scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 1000m, "ZAR", DateTimeOffset.Parse("2026-09-05T23:30:00Z"));
        scope.Rate("ZAR", "USD", 0.050m, new DateOnly(2026, 8, 1));
        ExchangeRate wrong = scope.Rate("ZAR", "USD", 0.060m, new DateOnly(2026, 9, 1));
        scope.Rate("ZAR", "USD", 0.070m, new DateOnly(2026, 9, 6));
        scope.Rate("EUR", "USD", 1.100m, new DateOnly(2026, 9, 1));
        await scope.Db.SaveChangesAsync();
        var corrected = new ExchangeRate(Guid.NewGuid(), "ZAR", "USD", 0.0555m, new DateOnly(2026, 9, 1), "Reserve Bank fixing",
            Now, "controller", wrong.Id);
        wrong.Supersede(corrected, "Keyed the wrong fixing.");
        scope.Db.ExchangeRates.Add(corrected);
        await scope.Db.SaveChangesAsync();

        EnterpriseConsolidationBuild result = await scope.BuildAsync("USD");

        var line = Assert.Single(result.Translations);
        Assert.Equal(corrected.Id, line.ExchangeRateId);
        Assert.Equal(new DateOnly(2026, 9, 1), line.RateEffectiveDate);
        Assert.Equal(55.50m, line.TranslatedAmount);
        Assert.Equal(55.50m, result.Run.GrossExpenses);
    }

    [Fact]
    public async Task Elimination_across_currencies_reports_the_translation_difference_as_its_own_line()
    {
        await using Scope scope = await Scope.CreateAsync();
        // Seller books ZAR 1,800 on 2 September; buyer books USD 100.08 on 4 September. At the 4 September
        // rate both sides agree, so the only difference is rate movement between the two dates.
        scope.Transaction(scope.SellerFarmId, FinanceEntryType.Revenue, 1800m, "ZAR", Now, scope.BuyerCompanyId, "IC-FX-1");
        scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 100.08m, "USD", Now.AddDays(2), scope.SellerCompanyId, "IC-FX-1");
        scope.Rate("ZAR", "USD", 0.0550m, new DateOnly(2026, 9, 1));
        scope.Rate("ZAR", "USD", 0.0556m, new DateOnly(2026, 9, 4));
        scope.Rule();
        await scope.Db.SaveChangesAsync();

        EnterpriseConsolidationBuild result = await scope.BuildAsync("USD");

        var entry = Assert.Single(result.Entries);
        Assert.Equal(99.00m, entry.SellerRevenue);
        Assert.Equal(100.08m, entry.BuyerExpense);
        Assert.Equal(99.00m, entry.EliminatedAmount);
        Assert.Equal(0m, entry.Difference);
        Assert.Equal(ConsolidationEntryStatus.Balanced, entry.Status);
        var difference = Assert.Single(result.TranslationDifferences);
        Assert.Equal(entry.Id, difference.EliminationEntryId);
        Assert.Equal(-1.08m, difference.Amount);
        Assert.Equal(new DateOnly(2026, 9, 4), difference.CommonRateDate);
        Assert.Equal(entry.SellerRevenue - entry.BuyerExpense, entry.Difference + difference.Amount);
        Assert.Equal(0, result.Run.ExceptionCount);
    }

    [Fact]
    public async Task Elimination_across_currencies_still_flags_a_real_mismatch()
    {
        await using Scope scope = await Scope.CreateAsync();
        scope.Transaction(scope.SellerFarmId, FinanceEntryType.Revenue, 1800m, "ZAR", Now, scope.BuyerCompanyId, "IC-FX-2");
        scope.Transaction(scope.BuyerFarmId, FinanceEntryType.Expense, 90m, "USD", Now, scope.SellerCompanyId, "IC-FX-2");
        scope.Rate("ZAR", "USD", 0.0550m, new DateOnly(2026, 9, 1));
        scope.Rule();
        await scope.Db.SaveChangesAsync();

        EnterpriseConsolidationBuild result = await scope.BuildAsync("USD");

        var entry = Assert.Single(result.Entries);
        Assert.Equal(9.00m, entry.Difference);
        Assert.Equal(ConsolidationEntryStatus.Exception, entry.Status);
        Assert.Empty(result.TranslationDifferences);
    }

    [Fact]
    public async Task Exchange_rates_are_append_only_except_for_being_superseded_once()
    {
        await using Scope scope = await Scope.CreateAsync();
        ExchangeRate original = scope.Rate("ZAR", "USD", 0.054m, new DateOnly(2026, 9, 1));
        await scope.Db.SaveChangesAsync();
        scope.Db.ExchangeRates.Remove(original);
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Db.SaveChangesAsync());
        scope.Db.Entry(original).State = EntityState.Unchanged;

        var replacement = new ExchangeRate(Guid.NewGuid(), "ZAR", "USD", 0.055m, new DateOnly(2026, 9, 1), "Corrected", Now, "controller", original.Id);
        original.Supersede(replacement, "Typo");
        scope.Db.ExchangeRates.Add(replacement);
        await scope.Db.SaveChangesAsync();
        Assert.Equal(replacement.Id, original.SupersededById);
        Assert.Throws<InvalidOperationException>(() => original.Supersede(
            new ExchangeRate(Guid.NewGuid(), "ZAR", "USD", 0.056m, new DateOnly(2026, 9, 1), "Again", Now, "controller", original.Id), "Again"));
        Assert.Throws<ArgumentException>(() => new ExchangeRate(Guid.NewGuid(), "USD", "USD", 1m, new DateOnly(2026, 9, 1), "Self", Now, "controller"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExchangeRate(Guid.NewGuid(), "ZAR", "USD", 0m, new DateOnly(2026, 9, 1), "Zero", Now, "controller"));
    }

    private sealed class Scope : IAsyncDisposable
    {
        private Scope(PlatformDbContext db) => Db = db;

        public PlatformDbContext Db { get; }
        public Guid RootId { get; } = Guid.NewGuid();
        public Guid SellerFarmId { get; } = Guid.NewGuid();
        public Guid BuyerFarmId { get; } = Guid.NewGuid();
        public Guid SellerCompanyId { get; } = Guid.NewGuid();
        public Guid BuyerCompanyId { get; } = Guid.NewGuid();

        public static async Task<Scope> CreateAsync()
        {
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            var scope = new Scope(new PlatformDbContext(options, new TenantContext(Guid.NewGuid())));
            Guid sellerNodeId = Guid.NewGuid(), buyerNodeId = Guid.NewGuid(), sellerFarmNodeId = Guid.NewGuid(), buyerFarmNodeId = Guid.NewGuid();
            scope.Db.OrganisationNodes.AddRange(
                new OrganisationNode(scope.RootId, "Holding", OrganisationNodeType.Organisation, "holding"),
                new OrganisationNode(sellerNodeId, "Seller Co", OrganisationNodeType.Organisation, "holding.seller", scope.RootId),
                new OrganisationNode(buyerNodeId, "Buyer Co", OrganisationNodeType.Organisation, "holding.buyer", scope.RootId),
                new OrganisationNode(sellerFarmNodeId, "Seller Farm", OrganisationNodeType.Farm, "holding.seller.farm", sellerNodeId),
                new OrganisationNode(buyerFarmNodeId, "Buyer Farm", OrganisationNodeType.Farm, "holding.buyer.farm", buyerNodeId));
            scope.Db.Farms.AddRange(new Farm(scope.SellerFarmId, sellerFarmNodeId, "Seller Farm", "SELL", "ZA", "Africa/Johannesburg"),
                new Farm(scope.BuyerFarmId, buyerFarmNodeId, "Buyer Farm", "BUY", "ZW", "Africa/Harare"));
            scope.Db.LegalCompanies.AddRange(
                new LegalCompany(scope.SellerCompanyId, sellerNodeId, "SELLCO", "Seller Company", "REG-S", null, "ZA", "ZAR", new DateOnly(2026, 1, 1), "secretary"),
                new LegalCompany(scope.BuyerCompanyId, buyerNodeId, "BUYCO", "Buyer Company", "REG-B", null, "ZW", "USD", new DateOnly(2026, 1, 1), "secretary"));
            await scope.Db.SaveChangesAsync();
            return scope;
        }

        public FinanceTransaction Transaction(Guid farmId, FinanceEntryType type, decimal amount, string currency,
            DateTimeOffset occurredAt, Guid? counterpartyCompanyId = null, string? intercompanyReference = null)
        {
            var transaction = new FinanceTransaction(Guid.NewGuid(), farmId, type, "Grain", amount, currency, occurredAt,
                FinanceSourceType.Manual, null, $"REF-{Guid.NewGuid():N}"[..20], null, null, occurredAt, "accountant", null,
                counterpartyCompanyId, intercompanyReference);
            Db.FinanceTransactions.Add(transaction);
            return transaction;
        }

        public ExchangeRate Rate(string baseCurrency, string quoteCurrency, decimal rate, DateOnly effectiveDate)
        {
            var record = new ExchangeRate(Guid.NewGuid(), baseCurrency, quoteCurrency, rate, effectiveDate, "Reserve Bank fixing", Now, "controller");
            Db.ExchangeRates.Add(record);
            return record;
        }

        public IntercompanyEliminationRule Rule()
        {
            var rule = new IntercompanyEliminationRule(Guid.NewGuid(), RootId, SellerCompanyId, BuyerCompanyId,
                "grain", 1, "Internal grain", "USD", 0.50m, new DateOnly(2026, 1, 1), null, "controller");
            rule.Approve(Now, "controller", "APP-1");
            Db.IntercompanyEliminationRules.Add(rule);
            return rule;
        }

        public Task<EnterpriseConsolidationBuild> BuildAsync(string currency) => new EnterpriseConsolidationEngine().BuildAsync(
            Guid.NewGuid(), RootId, PeriodStart, PeriodEnd, currency, "controller", Now.AddMinutes(1), Db, default);

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class TenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
        public bool IsResolved => true;
    }
}
