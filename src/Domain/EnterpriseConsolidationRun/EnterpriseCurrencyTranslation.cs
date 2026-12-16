using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun;

/// <summary>
/// One finance transaction that a consolidation run translated into its presentation currency,
/// with the original amount, the rate used and the exchange-rate record it came from.
/// </summary>
public sealed class EnterpriseCurrencyTranslation : TenantEntity
{
    private EnterpriseCurrencyTranslation() { }

    public EnterpriseCurrencyTranslation(Guid id, Guid consolidationRunId, Guid financeTransactionId,
        DateOnly transactionDate, string sourceCurrency, decimal originalAmount, string presentationCurrency,
        Guid exchangeRateId, DateOnly rateEffectiveDate, decimal rate, decimal translatedAmount) : base(id)
    {
        if (consolidationRunId == Guid.Empty || financeTransactionId == Guid.Empty || exchangeRateId == Guid.Empty)
            throw new ArgumentException("The run, transaction and exchange-rate record are required.");
        if (rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate));
        if (rateEffectiveDate > transactionDate)
            throw new ArgumentException("A rate cannot take effect after the transaction it translates.", nameof(rateEffectiveDate));
        ConsolidationRunId = consolidationRunId; FinanceTransactionId = financeTransactionId;
        TransactionDate = transactionDate;
        SourceCurrency = new CurrencyCode(sourceCurrency).Value;
        PresentationCurrency = new CurrencyCode(presentationCurrency).Value;
        if (SourceCurrency == PresentationCurrency)
            throw new ArgumentException("Only foreign-currency transactions are translated.", nameof(sourceCurrency));
        OriginalAmount = originalAmount; ExchangeRateId = exchangeRateId; RateEffectiveDate = rateEffectiveDate;
        Rate = rate; TranslatedAmount = translatedAmount;
    }

    public Guid ConsolidationRunId { get; private set; }
    public Guid FinanceTransactionId { get; private set; }
    public DateOnly TransactionDate { get; private set; }
    public string SourceCurrency { get; private set; } = string.Empty;
    public decimal OriginalAmount { get; private set; }
    public string PresentationCurrency { get; private set; } = string.Empty;
    public Guid ExchangeRateId { get; private set; }
    public DateOnly RateEffectiveDate { get; private set; }
    public decimal Rate { get; private set; }
    public decimal TranslatedAmount { get; private set; }
}
