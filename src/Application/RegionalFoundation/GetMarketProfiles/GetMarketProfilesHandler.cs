using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Localization;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.Common;
namespace EdgIQ.MurimiOS.Application.RegionalFoundation.GetMarketProfiles;
using MarketProfile = global::EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfile;
using MarketProfiles = global::EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfiles;

public sealed class GetMarketProfilesHandler() : IRequestHandler<GetMarketProfilesQuery, UseCaseResult>
{
    public Task<UseCaseResult> Handle(GetMarketProfilesQuery message, CancellationToken cancellationToken) =>
        Task.FromResult(GetMarketProfiles(message.locale));

    private static UseCaseResult GetMarketProfiles(string? locale)
    {
        string culture = LocaleFallback.Chain(locale).First(x => ServerText.Cultures.Contains(x));
        return UseCaseResults.Ok(new MarketProfileCatalogueResponse(MarketProfiles.CatalogueVersion, Iso4217.ListDate, culture,
            MarketProfiles.All.Select(x => ToResponse(x, locale)).ToArray()));
    }

    private static MarketProfileResponse ToResponse(MarketProfile profile, string? locale) => new(
        profile.CountryCode,
        ServerText.Get($"market.country.{profile.CountryCode}", locale, profile.CountryName),
        profile.RegionGroup,
        ServerText.Get($"market.region.{profile.RegionGroup}", locale, profile.RegionGroup.ToString()),
        profile.DefaultTimeZone,
        profile.DefaultCurrency,
        profile.SecondaryCurrencies,
        profile.CurrencyMinorUnits,
        profile.DefaultLocale,
        profile.CropYearStartMonth,
        profile.AreaUnit,
        profile.MassUnit,
        profile.VolumeUnit,
        profile.TemperatureUnit);
}
