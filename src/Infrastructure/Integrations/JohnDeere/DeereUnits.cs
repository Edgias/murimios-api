using System.Text.RegularExpressions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;

/// <summary>
/// Converts John Deere unit ids (for example <c>gal</c>, <c>lb1ac-1</c>, <c>seeds1ha-1</c>) to the platform's canonical
/// units at the adapter boundary: hectares for area, and L, kg or each for quantities (rates per hectare).
/// Units without a safe conversion (bushels, which depend on crop test weight, or percentages) return null so the
/// value is left out rather than guessed.
/// </summary>
public static partial class DeereUnits
{
    private static readonly Dictionary<string, (decimal Factor, string Unit)> Quantities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["l"] = (1m, "L"), ["ml"] = (0.001m, "L"), ["m3"] = (1_000m, "L"), ["hl"] = (100m, "L"),
        ["gal"] = (3.785411784m, "L"), ["qt"] = (0.946352946m, "L"), ["pt"] = (0.473176473m, "L"), ["floz"] = (0.0295735295625m, "L"),
        ["kg"] = (1m, "kg"), ["g"] = (0.001m, "kg"), ["mg"] = (0.000001m, "kg"), ["Mg"] = (1_000m, "kg"), ["t"] = (1_000m, "kg"),
        ["lb"] = (0.45359237m, "kg"), ["oz"] = (0.028349523125m, "kg"), ["ton"] = (907.18474m, "kg"), ["sh_ton"] = (907.18474m, "kg"),
        ["seeds"] = (1m, "each"), ["ksds"] = (1_000m, "each"), ["kseeds"] = (1_000m, "each"), ["count"] = (1m, "each")
    };

    private static readonly Dictionary<string, decimal> Areas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ha"] = 1m, ["ac"] = 0.40468564224m, ["m2"] = 0.0001m, ["ft2"] = 0.000009290304m
    };

    /// <summary>An area in hectares, or null when the unit is not an area.</summary>
    public static decimal? Hectares(decimal? value, string? unitId) =>
        value is { } number && unitId is not null && Areas.TryGetValue(unitId.Trim(), out decimal factor) ? Math.Round(number * factor, 6) : null;

    /// <summary>A total quantity in L, kg or each.</summary>
    public static (decimal Value, string Unit)? Quantity(decimal? value, string? unitId) =>
        value is { } number && unitId is not null && Quantities.TryGetValue(unitId.Trim(), out var unit)
            ? (Math.Round(number * unit.Factor, 6), unit.Unit) : null;

    /// <summary>A rate in L, kg or each per hectare, from ids like <c>gal1ac-1</c>.</summary>
    public static (decimal PerHectare, string Unit)? RatePerHectare(decimal? value, string? unitId)
    {
        if (value is not { } number || unitId is null) return null;
        Match match = RatePattern().Match(unitId.Trim());
        if (!match.Success || !Quantities.TryGetValue(match.Groups["quantity"].Value, out var quantity)
            || !Areas.TryGetValue(match.Groups["area"].Value, out decimal area)) return null;
        return (Math.Round(number * quantity.Factor / area, 6), quantity.Unit);
    }

    [GeneratedRegex("^(?<quantity>[A-Za-z0-9_]+?)1(?<area>ha|ac|m2|ft2)-1$")]
    private static partial Regex RatePattern();
}
