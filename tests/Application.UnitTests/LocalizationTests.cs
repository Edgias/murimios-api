using EdgIQ.MurimiOS.Application.Common.Localization;

namespace EdgIQ.MurimiOS.Application.UnitTests;

public sealed class LocalizationTests
{
    [Fact]
    public void Locale_chain_walks_parents_and_ends_in_english()
    {
        Assert.Equal(["sw-ke", "sw", "en"], LocaleFallback.Chain("sw-KE"));
        Assert.Equal(["en-za", "en"], LocaleFallback.Chain("en-ZA"));
        Assert.Equal(["en"], LocaleFallback.Chain(null));
        Assert.Equal(["en"], LocaleFallback.Chain("   "));
    }

    [Fact]
    public void Server_text_falls_back_to_english_and_english_is_the_only_shipped_language()
    {
        Assert.Equal(["en"], ServerText.Cultures);
        Assert.Equal("Zimbabwe", ServerText.Find("market.country.ZW", "sn-ZW"));
        Assert.Equal("East Africa", ServerText.Find("market.region.EastAfrica", "sw-TZ"));
        Assert.Null(ServerText.Find("no.such.key", "en"));
        Assert.Equal("fallback", ServerText.Get("no.such.key", "de-DE", "fallback"));
    }

    [Fact]
    public void Every_market_profile_has_english_names()
    {
        foreach (var profile in EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfiles.All)
        {
            Assert.Equal(profile.CountryName, ServerText.Find($"market.country.{profile.CountryCode}", "en"));
            Assert.NotNull(ServerText.Find($"market.region.{profile.RegionGroup}", "en"));
        }
    }
}
