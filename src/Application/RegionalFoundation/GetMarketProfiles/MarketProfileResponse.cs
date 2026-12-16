using EdgIQ.MurimiOS.Domain.MarketProfile;
namespace EdgIQ.MurimiOS.Application.RegionalFoundation.GetMarketProfiles;

public sealed record MarketProfileCatalogueResponse(
    string CatalogueVersion,
    string CurrencyListDate,
    string Culture,
    IReadOnlyList<MarketProfileResponse> Profiles);

public sealed record MarketProfileResponse(
    string CountryCode,
    string CountryName,
    MarketRegionGroup RegionGroup,
    string RegionName,
    string DefaultTimeZone,
    string DefaultCurrency,
    IReadOnlyList<string> SecondaryCurrencies,
    IReadOnlyDictionary<string, int> CurrencyMinorUnits,
    string DefaultLocale,
    int CropYearStartMonth,
    string AreaUnit,
    string MassUnit,
    string VolumeUnit,
    string TemperatureUnit);
