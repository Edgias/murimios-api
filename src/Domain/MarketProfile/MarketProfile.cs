using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.MarketProfile;

/// <summary>The launch region a market profile belongs to.</summary>
public enum MarketRegionGroup
{
    UnitedStates = 1,
    EuropeanUnion = 2,
    EastAfrica = 3,
    SouthernAfrica = 4
}

/// <summary>
/// Regional defaults for tenants in one country: time zone, currencies, locale, crop-year start and
/// measurement units. Applied to a tenant's regional settings at provisioning; the tenant can change any
/// of them afterwards.
/// </summary>
public sealed record MarketProfile(
    string CountryCode,
    string CountryName,
    MarketRegionGroup RegionGroup,
    string DefaultTimeZone,
    string DefaultCurrency,
    IReadOnlyList<string> SecondaryCurrencies,
    string DefaultLocale,
    int CropYearStartMonth,
    string AreaUnit,
    string MassUnit,
    string VolumeUnit,
    string TemperatureUnit)
{
    /// <summary>The default currency followed by the secondary currencies.</summary>
    public IReadOnlyList<string> AcceptedCurrencies => [DefaultCurrency, .. SecondaryCurrencies];

    /// <summary>ISO 4217 minor units of each accepted currency.</summary>
    public IReadOnlyDictionary<string, int> CurrencyMinorUnits =>
        AcceptedCurrencies.ToDictionary(code => code, Iso4217.MinorUnits, StringComparer.Ordinal);
}

/// <summary>
/// The versioned market-profile catalogue for the launch markets (ADR 0016): the United States, the 27 EU
/// member states and Zimbabwe, South Africa, Botswana, Zambia, Tanzania, Uganda and Kenya. Currency codes
/// and minor units come from <see cref="Iso4217"/>. Change <see cref="CatalogueVersion"/> whenever an entry
/// changes; tenants record the version they were provisioned with.
/// </summary>
public static class MarketProfiles
{
    public const string CatalogueVersion = "2026.12.1";

    // Crop-year start months are conventions, not sourced rules: calendar year in the northern hemisphere
    // and East Africa (two rainy seasons), August in southern Africa so the summer season (planted
    // October to December, harvested April to June) falls in one crop year. Tenants can change it.
    private const int CalendarYear = 1;
    private const int SouthernSeason = 8;

    private static readonly MarketProfile[] profiles =
    [
        // United States. Several time zones: Central is the default; provisioning can pass another.
        new("US", "United States", MarketRegionGroup.UnitedStates, "America/Chicago", "USD", [], "en-US", CalendarYear, "acre", "lb", "gal_us", "F"),

        // European Union member states (27). Bulgaria uses the euro from 1 January 2026.
        Eu("AT", "Austria", "Europe/Vienna", "EUR", "de-AT"),
        Eu("BE", "Belgium", "Europe/Brussels", "EUR", "nl-BE"),
        Eu("BG", "Bulgaria", "Europe/Sofia", "EUR", "bg-BG"),
        Eu("HR", "Croatia", "Europe/Zagreb", "EUR", "hr-HR"),
        Eu("CY", "Cyprus", "Asia/Nicosia", "EUR", "el-CY"),
        Eu("CZ", "Czechia", "Europe/Prague", "CZK", "cs-CZ"),
        Eu("DK", "Denmark", "Europe/Copenhagen", "DKK", "da-DK"),
        Eu("EE", "Estonia", "Europe/Tallinn", "EUR", "et-EE"),
        Eu("FI", "Finland", "Europe/Helsinki", "EUR", "fi-FI"),
        Eu("FR", "France", "Europe/Paris", "EUR", "fr-FR"),
        Eu("DE", "Germany", "Europe/Berlin", "EUR", "de-DE"),
        Eu("GR", "Greece", "Europe/Athens", "EUR", "el-GR"),
        Eu("HU", "Hungary", "Europe/Budapest", "HUF", "hu-HU"),
        Eu("IE", "Ireland", "Europe/Dublin", "EUR", "en-IE"),
        Eu("IT", "Italy", "Europe/Rome", "EUR", "it-IT"),
        Eu("LV", "Latvia", "Europe/Riga", "EUR", "lv-LV"),
        Eu("LT", "Lithuania", "Europe/Vilnius", "EUR", "lt-LT"),
        Eu("LU", "Luxembourg", "Europe/Luxembourg", "EUR", "fr-LU"),
        Eu("MT", "Malta", "Europe/Malta", "EUR", "en-MT"),
        Eu("NL", "Netherlands", "Europe/Amsterdam", "EUR", "nl-NL"),
        Eu("PL", "Poland", "Europe/Warsaw", "PLN", "pl-PL"),
        Eu("PT", "Portugal", "Europe/Lisbon", "EUR", "pt-PT"),
        Eu("RO", "Romania", "Europe/Bucharest", "RON", "ro-RO"),
        Eu("SK", "Slovakia", "Europe/Bratislava", "EUR", "sk-SK"),
        Eu("SI", "Slovenia", "Europe/Ljubljana", "EUR", "sl-SI"),
        Eu("ES", "Spain", "Europe/Madrid", "EUR", "es-ES"),
        Eu("SE", "Sweden", "Europe/Stockholm", "SEK", "sv-SE"),

        // East Africa. English locales: English is the only shipped language (task 26).
        Africa("KE", "Kenya", MarketRegionGroup.EastAfrica, "Africa/Nairobi", "KES", [], "en-KE", CalendarYear),
        Africa("TZ", "Tanzania", MarketRegionGroup.EastAfrica, "Africa/Dar_es_Salaam", "TZS", [], "en-TZ", CalendarYear),
        Africa("UG", "Uganda", MarketRegionGroup.EastAfrica, "Africa/Kampala", "UGX", [], "en-UG", CalendarYear),

        // Southern Africa. Zimbabwe records in US dollars and Zimbabwe Gold (ZWG) day to day.
        Africa("ZW", "Zimbabwe", MarketRegionGroup.SouthernAfrica, "Africa/Harare", "USD", ["ZWG"], "en-ZW", SouthernSeason),
        Africa("ZA", "South Africa", MarketRegionGroup.SouthernAfrica, "Africa/Johannesburg", "ZAR", [], "en-ZA", SouthernSeason),
        Africa("BW", "Botswana", MarketRegionGroup.SouthernAfrica, "Africa/Gaborone", "BWP", [], "en-BW", SouthernSeason),
        Africa("ZM", "Zambia", MarketRegionGroup.SouthernAfrica, "Africa/Lusaka", "ZMW", [], "en-ZM", SouthernSeason)
    ];

    private static readonly IReadOnlyDictionary<string, MarketProfile> byCountry =
        profiles.ToDictionary(x => x.CountryCode, StringComparer.Ordinal);

    public static IReadOnlyList<MarketProfile> All => profiles;

    public static MarketProfile? Find(string? countryCode) =>
        countryCode is not null && byCountry.TryGetValue(countryCode.Trim().ToUpperInvariant(), out MarketProfile? profile) ? profile : null;

    private static MarketProfile Eu(string country, string name, string timeZone, string currency, string locale) =>
        new(country, name, MarketRegionGroup.EuropeanUnion, timeZone, currency, [], locale, CalendarYear, "ha", "kg", "L", "C");

    private static MarketProfile Africa(string country, string name, MarketRegionGroup group, string timeZone,
        string currency, string[] secondary, string locale, int cropYearStartMonth) =>
        new(country, name, group, timeZone, currency, secondary, locale, cropYearStartMonth, "ha", "kg", "L", "C");
}
