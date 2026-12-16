using System.Globalization;
using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Domain.MarketProfile;

namespace EdgIQ.MurimiOS.Domain.UnitTests;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;
using LabourCostEntry = global::EdgIQ.MurimiOS.Domain.LabourCostEntry.LabourCostEntry;
using MarketProfile = global::EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfile;
using TenantRegionalSettings = global::EdgIQ.MurimiOS.Domain.TenantRegionalSettings.TenantRegionalSettings;

public sealed class MarketProfileTests
{
    private static readonly string[] EuMembers =
        ["AT", "BE", "BG", "HR", "CY", "CZ", "DK", "EE", "FI", "FR", "DE", "GR", "HU", "IE", "IT", "LV", "LT", "LU", "MT", "NL", "PL", "PT", "RO", "SK", "SI", "ES", "SE"];

    public static TheoryData<string> LaunchCountries => new(MarketProfiles.All.Select(x => x.CountryCode));

    [Fact]
    public void Catalogue_covers_the_usa_every_eu_member_state_and_the_seven_african_markets()
    {
        Assert.Equal(["US"], Codes(MarketRegionGroup.UnitedStates));
        Assert.Equal(EuMembers.Order(), Codes(MarketRegionGroup.EuropeanUnion));
        Assert.Equal(["KE", "TZ", "UG"], Codes(MarketRegionGroup.EastAfrica));
        Assert.Equal(["BW", "ZA", "ZM", "ZW"], Codes(MarketRegionGroup.SouthernAfrica));
        Assert.Equal(35, MarketProfiles.All.Select(x => x.CountryCode).Distinct().Count());
        Assert.Equal("ZWG", Assert.Single(MarketProfiles.Find("zw")!.SecondaryCurrencies));
        Assert.Null(MarketProfiles.Find("BR"));

        static string[] Codes(MarketRegionGroup group) =>
            MarketProfiles.All.Where(x => x.RegionGroup == group).Select(x => x.CountryCode).Order().ToArray();
    }

    [Theory]
    [MemberData(nameof(LaunchCountries))]
    public void Profile_is_valid_and_applies_to_new_regional_settings(string countryCode)
    {
        MarketProfile profile = MarketProfiles.Find(countryCode)!;
        Assert.All(profile.AcceptedCurrencies, code => Assert.True(Iso4217.IsActive(code), code));
        Assert.Equal(CultureInfo.GetCultureInfo(profile.DefaultLocale).Name, profile.DefaultLocale);

        var settings = TenantRegionalSettings.FromMarketProfile(Guid.NewGuid(), profile);

        Assert.Equal(profile.CountryCode, settings.CountryCode);
        Assert.Equal(profile.DefaultCurrency, settings.CurrencyCode);
        Assert.Equal(profile.SecondaryCurrencies, settings.SecondaryCurrencies);
        Assert.Equal(profile.DefaultLocale, settings.Locale);
        Assert.Equal(profile.DefaultTimeZone, settings.TimeZone);
        Assert.Equal(profile.CropYearStartMonth, settings.CropYearStartMonth);
        Assert.Equal((profile.AreaUnit, profile.MassUnit, profile.VolumeUnit, profile.TemperatureUnit),
            (settings.AreaUnit, settings.MassUnit, settings.VolumeUnit, settings.TemperatureUnit));
        Assert.Equal(MarketProfiles.CatalogueVersion, settings.MarketProfileVersion);
    }

    [Fact]
    public void Launch_currencies_use_iso_4217_minor_units()
    {
        Assert.Equal(0, Iso4217.MinorUnits("UGX"));
        foreach (string code in new[] { "USD", "EUR", "CZK", "DKK", "HUF", "PLN", "RON", "SEK", "ZAR", "BWP", "ZMW", "ZWG", "TZS", "KES" })
            Assert.Equal(2, Iso4217.MinorUnits(code));
        Assert.False(Iso4217.IsActive("BGN"));
        Assert.False(Iso4217.IsActive("ZWL"));
        Assert.Equal(3, Iso4217.MinorUnits("KWD"));
        Assert.Equal(2, Iso4217.StoredDecimals("KWD"));
        Assert.Equal(2, Iso4217.MinorUnits("XYZ"));
    }

    [Fact]
    public void Two_decimal_currency_rounds_to_cents()
    {
        Assert.Equal(10.13m, Iso4217.Round(10.125m, "USD"));
        Assert.Equal(-10.13m, Iso4217.Round(-10.125m, "usd"));
        var transaction = Transaction(1250.555m, "EUR");
        Assert.Equal(1250.56m, transaction.Amount);
        Assert.Equal(25.13m, Labour(2.5m, 10.05m, "ZAR").TotalCost);
        Assert.Equal("USD 1,234.50", new Money(1234.5m, new CurrencyCode("USD")).Format("en-US"));
    }

    [Fact]
    public void Zero_decimal_currency_rounds_to_whole_units()
    {
        Assert.Equal(1_501m, Iso4217.Round(1_500.5m, "UGX"));
        Assert.Equal(1_500m, Iso4217.Round(1_500.49m, "UGX"));
        Assert.Equal(150_001m, Transaction(150_000.5m, "UGX").Amount);
        Assert.Equal(18_750m, Labour(2.5m, 7_499.9m, "UGX").TotalCost);
        Assert.Equal("UGX 1,501", new Money(1_500.5m, new CurrencyCode("UGX")).Format("en-UG"));
        Assert.Equal(new Money(1_501m, new CurrencyCode("UGX")), new Money(1_500.5m, new CurrencyCode("UGX")).Round());
    }

    [Fact]
    public void Secondary_currencies_are_normalized_and_exclude_the_primary()
    {
        var settings = TenantRegionalSettings.FromMarketProfile(Guid.NewGuid(), MarketProfiles.Find("ZA")!);
        Assert.Empty(settings.SecondaryCurrencies);

        settings.SetSecondaryCurrencies(["usd", "ZAR", "USD", "bwp"]);
        Assert.Equal(["USD", "BWP"], settings.SecondaryCurrencies);
        Assert.Equal(["ZAR", "USD", "BWP"], settings.AcceptedCurrencies);

        settings.Update("ZA", "USD", "en-ZA", "Africa/Johannesburg", 8, "ha", "kg", "L", "C");
        Assert.Equal(["BWP"], settings.SecondaryCurrencies);

        Assert.Throws<ArgumentException>(() => settings.SetSecondaryCurrencies(["ZWL"]));
        settings.SetSecondaryCurrencies([]);
        Assert.Empty(settings.SecondaryCurrencies);
    }

    [Fact]
    public void Profile_overrides_for_time_zone_keep_the_rest_of_the_profile()
    {
        var settings = TenantRegionalSettings.FromMarketProfile(Guid.NewGuid(), MarketProfiles.Find("US")!, timeZone: "America/Los_Angeles");
        Assert.Equal("America/Los_Angeles", settings.TimeZone);
        Assert.Equal("acre", settings.AreaUnit);
        Assert.Equal("F", settings.TemperatureUnit);
    }

    private static FinanceTransaction Transaction(decimal amount, string currency) => new(Guid.NewGuid(), Guid.NewGuid(),
        FinanceEntryType.Expense, "Inputs", amount, currency, DateTimeOffset.UtcNow, FinanceSourceType.Manual, null,
        "REF-1", null, null, DateTimeOffset.UtcNow, "tester");

    private static LabourCostEntry Labour(decimal hours, decimal rate, string currency) => new(Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), null, null, null, "worker-1", DateTimeOffset.UtcNow, hours, rate, currency, null);
}
