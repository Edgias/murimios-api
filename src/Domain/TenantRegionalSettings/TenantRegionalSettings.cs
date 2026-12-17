using System.Globalization;
using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Domain.MarketProfile;

namespace EdgIQ.MurimiOS.Domain.TenantRegionalSettings;

public sealed class TenantRegionalSettings : TenantEntity
{
    private TenantRegionalSettings() { }

    public TenantRegionalSettings(
        Guid id,
        string countryCode,
        string currencyCode,
        string locale,
        string timeZone,
        int cropYearStartMonth,
        string areaUnit,
        string massUnit,
        string volumeUnit,
        string temperatureUnit) : base(id)
    {
        Update(countryCode, currencyCode, locale, timeZone, cropYearStartMonth,
            areaUnit, massUnit, volumeUnit, temperatureUnit);
    }

    public string CountryCode { get; private set; } = string.Empty;
    public string CurrencyCode { get; private set; } = string.Empty;
    public string Locale { get; private set; } = string.Empty;
    public string TimeZone { get; private set; } = string.Empty;
    public int CropYearStartMonth { get; private set; }
    public string AreaUnit { get; private set; } = string.Empty;
    public string MassUnit { get; private set; } = string.Empty;
    public string VolumeUnit { get; private set; } = string.Empty;
    public string TemperatureUnit { get; private set; } = string.Empty;

    /// <summary>
    /// Further currencies the tenant records in day to day, besides <see cref="CurrencyCode"/>. Each
    /// transaction keeps its own currency; reports are per currency and translate only when asked.
    /// </summary>
    public string[] SecondaryCurrencies { get; private set; } = [];

    /// <summary>The market-profile catalogue version applied at provisioning; null when none was applied.</summary>
    public string? MarketProfileVersion { get; private set; }

    public const int MaximumSecondaryCurrencies = 10;

    /// <summary>The primary currency followed by the secondary currencies.</summary>
    public IReadOnlyList<string> AcceptedCurrencies => [CurrencyCode, .. SecondaryCurrencies];

    /// <summary>Regional settings with every default taken from a market profile.</summary>
    public static TenantRegionalSettings FromMarketProfile(Guid id, MarketProfile.MarketProfile profile,
        string? currencyCode = null, string? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var settings = new TenantRegionalSettings(id, profile.CountryCode, currencyCode ?? profile.DefaultCurrency,
            profile.DefaultLocale, timeZone ?? profile.DefaultTimeZone, profile.CropYearStartMonth,
            profile.AreaUnit, profile.MassUnit, profile.VolumeUnit, profile.TemperatureUnit);
        settings.CompleteMarketProfile(profile);
        return settings;
    }

    /// <summary>Replaces every setting with the market profile's defaults.</summary>
    public void ApplyMarketProfile(MarketProfile.MarketProfile profile, string? currencyCode = null, string? timeZone = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Update(profile.CountryCode, currencyCode ?? profile.DefaultCurrency, profile.DefaultLocale,
            timeZone ?? profile.DefaultTimeZone, profile.CropYearStartMonth, profile.AreaUnit, profile.MassUnit,
            profile.VolumeUnit, profile.TemperatureUnit);
        CompleteMarketProfile(profile);
    }

    /// <summary>
    /// Sets the secondary currencies. Each must be an active ISO 4217 code; the primary currency and
    /// duplicates are dropped.
    /// </summary>
    public void SetSecondaryCurrencies(IEnumerable<string>? currencies)
    {
        string[] normalized = (currencies ?? []).Select(code => new CurrencyCode(code).Value).Distinct(StringComparer.Ordinal)
            .Where(code => code != CurrencyCode).ToArray();
        string? unknown = normalized.FirstOrDefault(code => !Iso4217.IsActive(code));
        if (unknown is not null)
            throw new ArgumentException($"'{unknown}' is not an active ISO 4217 currency code.", nameof(currencies));
        if (normalized.Length > MaximumSecondaryCurrencies)
            throw new ArgumentException($"At most {MaximumSecondaryCurrencies} secondary currencies are allowed.", nameof(currencies));
        SecondaryCurrencies = normalized;
    }

    private void CompleteMarketProfile(MarketProfile.MarketProfile profile)
    {
        SetSecondaryCurrencies(profile.AcceptedCurrencies);
        MarketProfileVersion = MarketProfiles.CatalogueVersion;
    }

    public void Update(
        string countryCode,
        string currencyCode,
        string locale,
        string timeZone,
        int cropYearStartMonth,
        string areaUnit,
        string massUnit,
        string volumeUnit,
        string temperatureUnit)
    {
        CountryCode = NormalizeCountry(countryCode);
        CurrencyCode = new CurrencyCode(currencyCode).Value;
        Locale = NormalizeLocale(locale);
        TimeZone = RegionalTime.ResolveTimeZone(timeZone).Id;
        if (cropYearStartMonth is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(cropYearStartMonth), "Crop-year start month must be between 1 and 12.");
        CropYearStartMonth = cropYearStartMonth;
        AreaUnit = MeasurementUnits.Normalize(areaUnit, UnitDimension.Area);
        MassUnit = MeasurementUnits.Normalize(massUnit, UnitDimension.Mass);
        VolumeUnit = MeasurementUnits.Normalize(volumeUnit, UnitDimension.Volume);
        TemperatureUnit = MeasurementUnits.Normalize(temperatureUnit, UnitDimension.Temperature);
        if (SecondaryCurrencies.Contains(CurrencyCode, StringComparer.Ordinal))
            SecondaryCurrencies = SecondaryCurrencies.Where(code => code != CurrencyCode).ToArray();
    }

    private static string NormalizeCountry(string value)
    {
        string normalized = value?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalized.Length != 2 || normalized.Any(character => !char.IsAsciiLetter(character)))
            throw new ArgumentException("A two-letter ISO 3166-1 country code is required.", nameof(value));
        return normalized;
    }

    private static string NormalizeLocale(string value)
    {
        string normalized = value?.Trim() ?? string.Empty;
        try
        {
            return CultureInfo.GetCultureInfo(normalized).Name;
        }
        catch (CultureNotFoundException exception)
        {
            throw new ArgumentException($"Unknown locale '{normalized}'.", nameof(value), exception);
        }
    }
}
