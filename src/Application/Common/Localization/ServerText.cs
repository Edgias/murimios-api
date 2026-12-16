using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;

namespace EdgIQ.MurimiOS.Application.Common.Localization;

/// <summary>
/// User-facing server text by locale. Each language is one embedded JSON object of key to text under
/// <c>Common/Localization/ServerText/{culture}.json</c>; a lookup walks <see cref="LocaleFallback.Chain"/>
/// and ends at English, so adding a language is adding a file. English is the only language shipped.
/// Notification e-mails use the same fallback through their own templates.
/// </summary>
public static class ServerText
{
    private const string ResourcePrefix = "MurimiOS.ServerText.";

    private static readonly Lazy<FrozenDictionary<string, FrozenDictionary<string, string>>> catalogues = new(Load);

    /// <summary>Cultures that have a text file, lower case.</summary>
    public static IReadOnlyCollection<string> Cultures => catalogues.Value.Keys;

    /// <summary>The text for <paramref name="key"/> in the closest available culture, or null when no culture has it.</summary>
    public static string? Find(string key, string? locale)
    {
        foreach (string culture in LocaleFallback.Chain(locale))
            if (catalogues.Value.TryGetValue(culture, out FrozenDictionary<string, string>? texts)
                && texts.TryGetValue(key, out string? text)) return text;
        return null;
    }

    /// <summary>The text for <paramref name="key"/>, or <paramref name="fallback"/> when no culture has it.</summary>
    public static string Get(string key, string? locale, string fallback) => Find(key, locale) ?? fallback;

    private static FrozenDictionary<string, FrozenDictionary<string, string>> Load()
    {
        Assembly assembly = typeof(ServerText).Assembly;
        var result = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.Ordinal);
        foreach (string name in assembly.GetManifestResourceNames().Where(x => x.StartsWith(ResourcePrefix, StringComparison.Ordinal)
            && x.EndsWith(".json", StringComparison.Ordinal)))
        {
            string culture = name[ResourcePrefix.Length..^".json".Length].ToLowerInvariant();
            using Stream stream = assembly.GetManifestResourceStream(name)!;
            Dictionary<string, string> texts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
                ?? throw new InvalidOperationException($"Server text file '{culture}.json' is empty.");
            result[culture] = texts.ToFrozenDictionary(StringComparer.Ordinal);
        }
        return result.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
