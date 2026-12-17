using Microsoft.EntityFrameworkCore;
using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Application.Common.Finance;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;

/// <summary>
/// Picks recorded exchange rates for a consolidation. A foreign amount is translated with the
/// current (not superseded) rate for the pair "transaction currency to presentation currency" whose
/// effective date is the latest on or before the transaction date. Inverse or cross rates are never
/// derived: the pair must be recorded as such.
/// </summary>
internal sealed class CurrencyTranslator
{
    private readonly Dictionary<string, ExchangeRate[]> ratesByBase;
    private readonly string presentationCurrency;
    private readonly HashSet<ExchangeRate> used = [];

    private CurrencyTranslator(string presentationCurrency, IEnumerable<ExchangeRate> rates)
    {
        this.presentationCurrency = presentationCurrency;
        ratesByBase = rates.GroupBy(x => x.BaseCurrency, StringComparer.Ordinal).ToDictionary(x => x.Key,
            x => x.OrderByDescending(r => r.EffectiveDate).ThenByDescending(r => r.RecordedAt).ThenByDescending(r => r.Id).ToArray(),
            StringComparer.Ordinal);
    }

    public IReadOnlyCollection<ExchangeRate> UsedRates => used;

    public static async Task<CurrencyTranslator> LoadAsync(IReadOnlyCollection<FinanceTransaction> transactions,
        string presentationCurrency, DateOnly latestDate, IPlatformDbContext db, CancellationToken cancellationToken)
    {
        string[] foreign = transactions.Select(x => x.Currency).Where(x => x != presentationCurrency).Distinct().ToArray();
        if (foreign.Length == 0) return new CurrencyTranslator(presentationCurrency, []);
        ExchangeRate[] rates = await db.ExchangeRates.AsNoTracking()
            .Where(x => foreign.Contains(x.BaseCurrency) && x.QuoteCurrency == presentationCurrency
                && x.SupersededById == null && x.EffectiveDate <= latestDate)
            .ToArrayAsync(cancellationToken);
        return new CurrencyTranslator(presentationCurrency, rates);
    }

    public ExchangeRate? RateFor(string currency, DateOnly date)
    {
        if (!ratesByBase.TryGetValue(currency, out ExchangeRate[]? candidates)) return null;
        ExchangeRate? rate = candidates.FirstOrDefault(x => x.EffectiveDate <= date);
        if (rate is not null) used.Add(rate);
        return rate;
    }

    /// <summary>
    /// Translates a signed amount into <paramref name="presentationCurrency"/>; rounding follows that
    /// currency's ISO 4217 minor units, as for finance transactions.
    /// </summary>
    public static decimal Translate(decimal amount, decimal rate, string presentationCurrency) =>
        Iso4217.Round(amount * rate, presentationCurrency);

    public decimal TranslateAt(FinanceTransaction transaction, DateOnly date)
    {
        if (transaction.Currency == presentationCurrency) return transaction.SignedAmount;
        ExchangeRate rate = RateFor(transaction.Currency, date)
            ?? throw new InvalidOperationException($"No {transaction.Currency}/{presentationCurrency} rate is effective on {date:yyyy-MM-dd}.");
        return Translate(transaction.SignedAmount, rate.Rate, presentationCurrency);
    }
}
