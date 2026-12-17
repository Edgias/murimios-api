using System.Globalization;

namespace EdgIQ.MurimiOS.Application.Common.Localization;

/// <summary>The order in which localized resources are looked up for a requested locale.</summary>
public static class LocaleFallback
{
    /// <summary>English is the fallback for every lookup and the only language shipped today.</summary>
    public const string DefaultCulture = "en";

    /// <summary>
    /// Lower-case culture names to try: the requested culture, then its parents (for example
    /// <c>en-ke</c>, <c>en</c>), then <see cref="DefaultCulture"/>. An unknown or empty locale yields only
    /// the default.
    /// </summary>
    public static IEnumerable<string> Chain(string? requested)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(requested))
        {
            CultureInfo? culture = null;
            try { culture = CultureInfo.GetCultureInfo(requested.Trim()); }
            catch (CultureNotFoundException) { }
            for (; culture is not null && !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
            {
                string name = culture.Name.ToLowerInvariant();
                if (seen.Add(name)) yield return name;
            }
        }
        if (seen.Add(DefaultCulture)) yield return DefaultCulture;
    }
}
