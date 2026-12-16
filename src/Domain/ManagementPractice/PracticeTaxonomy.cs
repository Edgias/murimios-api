namespace EdgIQ.MurimiOS.Domain.ManagementPractice;

/// <summary>One management practice: a code within a category, such as <c>tillage/no_till</c>.</summary>
public sealed record PracticeTaxonomyEntry(string Category, string Code, string Name);

/// <summary>
/// The versioned starter taxonomy shared by every tenant. Tenants add their own codes as
/// <see cref="PracticeDefinition"/> rows; they cannot redefine a starter code. Change this set only by
/// publishing a new <see cref="Version"/>, because projection runs record the version they captured.
/// </summary>
public static class PracticeTaxonomy
{
    public const string Version = "murimios-practices-v1";

    public const string Tillage = "tillage";
    public const string Irrigation = "irrigation";
    public const string Establishment = "establishment";
    public const string CropProtection = "crop_protection";

    /// <summary>The group name the comparison uses for crop zones with no practice in the requested category.</summary>
    public const string Unspecified = "unspecified";

    public static IReadOnlyList<string> StarterCategories { get; } = [Tillage, Irrigation, Establishment, CropProtection];

    public static IReadOnlyList<PracticeTaxonomyEntry> StarterPractices { get; } =
    [
        new(Tillage, "conventional", "Conventional tillage (plough or disc)"),
        new(Tillage, "reduced", "Reduced or minimum tillage"),
        new(Tillage, "strip_till", "Strip tillage"),
        new(Tillage, "no_till", "No-till"),
        new(Irrigation, "rainfed", "Rain-fed (no irrigation)"),
        new(Irrigation, "centre_pivot", "Centre pivot"),
        new(Irrigation, "sprinkler", "Sprinkler"),
        new(Irrigation, "drip", "Drip"),
        new(Irrigation, "furrow", "Furrow"),
        new(Irrigation, "flood", "Flood"),
        new(Establishment, "direct_drilled", "Direct drilled"),
        new(Establishment, "precision_planted", "Precision planted"),
        new(Establishment, "broadcast", "Broadcast seeded"),
        new(Establishment, "transplanted", "Transplanted"),
        new(CropProtection, "calendar_spray", "Calendar spray programme"),
        new(CropProtection, "integrated_pest_management", "Integrated pest management"),
        new(CropProtection, "biological", "Biological control"),
        new(CropProtection, "organic", "Organic programme")
    ];

    public static bool IsStarter(string category, string code) =>
        StarterPractices.Any(x => x.Category == category && x.Code == code);

    /// <summary>Normalises and validates a category or practice code: lower case, a letter first, then letters, digits or underscores.</summary>
    public static string NormalizeCode(string? value, string parameter)
    {
        string result = value?.Trim().ToLowerInvariant() ?? string.Empty;
        if (result.Length is < 2 or > 60 || !char.IsAsciiLetterLower(result[0])
            || !result.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_'))
        {
            throw new ArgumentException(
                $"{parameter} must be 2 to 60 characters of lower-case letters, digits or underscores, starting with a letter.",
                parameter);
        }

        if (result == Unspecified)
        {
            throw new ArgumentException($"'{Unspecified}' is reserved for crop zones without a practice.", parameter);
        }

        return result;
    }
}
