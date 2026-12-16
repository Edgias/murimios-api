using System.Text.Json;

namespace EdgIQ.MurimiOS.Domain.ReferenceCatalogue;

/// <summary>
/// Crop family is reference data kept on the tenant's crop catalogue: a <see cref="ReferenceCatalogue"/> with
/// key <see cref="CatalogueKey"/> whose items carry a <c>family</c> attribute, for example
/// <c>{ "family": "brassica" }</c>. Rotation rules can then target a whole family.
/// </summary>
public static class CropFamilies
{
    public const string CatalogueKey = "crops";
    public const string AttributeName = "family";
    public const int MaximumLength = 60;

    /// <summary>Lower-cases a family name and turns spaces and hyphens into underscores.</summary>
    public static string Normalize(string? value, string parameter = "family")
    {
        string result = (value ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        if (result.Length is 0 or > MaximumLength || !char.IsAsciiLetterLower(result[0])
            || result.Any(character => !(char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_')))
        {
            throw new ArgumentException(
                $"A crop family must start with a letter and use only letters, digits, spaces, hyphens or underscores (at most {MaximumLength}).",
                parameter);
        }

        return result;
    }

    /// <summary>Reads the normalised family from a crop catalogue item's attributes, or null when none is set.</summary>
    public static string? FromAttributes(string attributesJson)
    {
        using JsonDocument document = JsonDocument.Parse(string.IsNullOrWhiteSpace(attributesJson) ? "{}" : attributesJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty(AttributeName, out JsonElement family))
        {
            return null;
        }

        if (family.ValueKind == JsonValueKind.Null) return null;
        if (family.ValueKind != JsonValueKind.String)
            throw new ArgumentException("The crop catalogue family attribute must be a string.", AttributeName);
        return Normalize(family.GetString(), AttributeName);
    }
}
