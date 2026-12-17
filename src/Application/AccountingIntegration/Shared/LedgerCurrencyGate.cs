using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;

/// <summary>
/// A journal carries its own currency. A ledger company without multi-currency accepts only its home currency,
/// so anything else is refused with an explanation. Recorded exchange rates (task 09) are used only to show what
/// the amount would be in the home currency; MurimiOS never converts a posting.
/// </summary>
public static class LedgerCurrencyGate
{
    public static async Task<UseCaseResult?> CheckAsync(AccountingCompanyProfile company, string currency, decimal total,
        DateOnly rateDate, IPlatformDbContext db, CancellationToken cancellationToken)
    {
        if (company.MultiCurrencyEnabled || company.HomeCurrency.Equals(currency, StringComparison.Ordinal)) return null;
        // Same rule as consolidation translation: the current recorded rate for the pair, latest on or before the date.
        ExchangeRate? rate = await db.ExchangeRates.AsNoTracking()
            .Where(x => x.BaseCurrency == currency && x.QuoteCurrency == company.HomeCurrency && x.SupersededById == null && x.EffectiveDate <= rateDate)
            .OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.RecordedAt).FirstOrDefaultAsync(cancellationToken);
        return UseCaseResults.UnprocessableEntity(new
        {
            code = "journal_currency_unsupported",
            message = $"The ledger company '{company.CompanyName}' keeps its books in {company.HomeCurrency} and multi-currency is off, "
                + $"so a {currency} journal cannot be posted. Record these costs in {company.HomeCurrency}, or turn on multi-currency in the ledger.",
            homeCurrency = company.HomeCurrency,
            journalCurrency = currency,
            journalTotal = total,
            displayOnly = rate is null ? null : new
            {
                rate = rate.Rate, rate.EffectiveDate, rate.Source,
                totalInHomeCurrency = CurrencyTranslator.Translate(total, rate.Rate, company.HomeCurrency)
            }
        });
    }

}
