using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.ExchangeRate;

/// <summary>
/// A tenant-recorded exchange rate: one unit of <see cref="BaseCurrency"/> is worth <see cref="Rate"/>
/// units of <see cref="QuoteCurrency"/> from <see cref="EffectiveDate"/>. Records are append-only. A
/// correction is a new record whose <see cref="SupersedesId"/> names the record it replaces; the
/// replaced record is marked with <see cref="SupersededById"/> and a correction reason.
/// </summary>
public sealed class ExchangeRate : TenantEntity
{
    public const int RateScale = 10;

    private ExchangeRate() { }

    public ExchangeRate(Guid id, string baseCurrency, string quoteCurrency, decimal rate, DateOnly effectiveDate,
        string source, DateTimeOffset recordedAt, string recordedBy, Guid? supersedesId = null) : base(id)
    {
        BaseCurrency = new CurrencyCode(baseCurrency).Value;
        QuoteCurrency = new CurrencyCode(quoteCurrency).Value;
        if (BaseCurrency == QuoteCurrency)
            throw new ArgumentException("An exchange rate needs two different currencies.", nameof(quoteCurrency));
        if (rate <= 0) throw new ArgumentOutOfRangeException(nameof(rate), "An exchange rate must be greater than zero.");
        if (decimal.Round(rate, RateScale) != rate)
            throw new ArgumentException($"An exchange rate cannot have more than {RateScale} decimal places.", nameof(rate));
        if (effectiveDate == default) throw new ArgumentException("An effective date is required.", nameof(effectiveDate));
        if (supersedesId == Guid.Empty || supersedesId == id)
            throw new ArgumentException("A superseded rate must be a different, non-empty record.", nameof(supersedesId));
        Rate = rate;
        EffectiveDate = effectiveDate;
        Source = RequireText(source, nameof(source), 160);
        RecordedAt = recordedAt.ToUniversalTime();
        RecordedBy = RequireText(recordedBy, nameof(recordedBy), 240);
        SupersedesId = supersedesId;
    }

    public string BaseCurrency { get; private set; } = string.Empty;
    public string QuoteCurrency { get; private set; } = string.Empty;
    public decimal Rate { get; private set; }
    public DateOnly EffectiveDate { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public DateTimeOffset RecordedAt { get; private set; }
    public string RecordedBy { get; private set; } = string.Empty;
    public Guid? SupersedesId { get; private set; }
    public Guid? SupersededById { get; private set; }
    public string? CorrectionReason { get; private set; }
    public bool IsCurrent => SupersededById is null;

    public void Supersede(ExchangeRate replacement, string reason)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        if (replacement.Id == Id || replacement.SupersedesId != Id)
            throw new ArgumentException("The replacement rate must name this rate as the one it supersedes.", nameof(replacement));
        if (replacement.BaseCurrency != BaseCurrency || replacement.QuoteCurrency != QuoteCurrency)
            throw new ArgumentException("A correction must keep the same currency pair.", nameof(replacement));
        if (SupersededById is not null)
            throw new InvalidOperationException("This exchange rate has already been superseded.");
        SupersededById = replacement.Id;
        CorrectionReason = RequireText(reason, nameof(reason), 2_000);
    }

    private static string RequireText(string? value, string parameter, int maximumLength)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximumLength)
            throw new ArgumentException($"{parameter} must contain between 1 and {maximumLength} characters.", parameter);
        return result;
    }
}
