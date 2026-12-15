namespace EdgIQ.MurimiOS.Application.Common.Finance;

/// <summary>A currency pair and date for which a consolidation needed a recorded rate and found none.</summary>
public sealed record MissingExchangeRate(string BaseCurrency, string QuoteCurrency, DateOnly Date) : IComparable<MissingExchangeRate>
{
    public int CompareTo(MissingExchangeRate? other)
    {
        if (other is null) return 1;
        int result = string.CompareOrdinal(BaseCurrency, other.BaseCurrency);
        if (result == 0) result = string.CompareOrdinal(QuoteCurrency, other.QuoteCurrency);
        return result == 0 ? Date.CompareTo(other.Date) : result;
    }
}

/// <summary>
/// Thrown when a consolidation includes a foreign-currency transaction with no recorded rate. The
/// run fails rather than assuming a rate of one or leaving the transaction out.
/// </summary>
public sealed class MissingExchangeRateException(IReadOnlyList<MissingExchangeRate> missing)
    : InvalidOperationException(
        "Exchange rates are missing for " + string.Join(", ", missing.Select(x => $"{x.BaseCurrency}/{x.QuoteCurrency} on {x.Date:yyyy-MM-dd}")) + ".")
{
    public IReadOnlyList<MissingExchangeRate> Missing { get; } = missing;
}
