namespace EdgIQ.MurimiOS.Application.Common.Machinery;

/// <summary>The ISO 11783-11 data dictionary identifiers the platform interprets.</summary>
public static class IsoXmlDdi
{
    /// <summary>Setpoint volume per area application rate, mm³/m², resolution 0.01.</summary>
    public const int SetpointVolumePerArea = 0x0001;
    /// <summary>Setpoint mass per area application rate, mg/m², resolution 1.</summary>
    public const int SetpointMassPerArea = 0x0006;
    /// <summary>Setpoint count per area application rate, /m², resolution 0.001.</summary>
    public const int SetpointCountPerArea = 0x000B;
    /// <summary>Application total volume, L, resolution 1.</summary>
    public const int TotalVolume = 0x0050;
    /// <summary>Application total mass, kg, resolution 1.</summary>
    public const int TotalMass = 0x0051;
    /// <summary>Application total count, resolution 1.</summary>
    public const int TotalCount = 0x0052;
    /// <summary>Total area, m², resolution 1.</summary>
    public const int TotalArea = 0x0074;

    public static bool IsApplicationTotal(int ddi) => ddi is TotalVolume or TotalMass or TotalCount;

    /// <summary>Converts an application total to the platform's canonical unit (L, kg or each).</summary>
    public static (decimal Quantity, string Unit)? Total(int ddi, long value) => ddi switch
    {
        TotalVolume => (value, "L"),
        TotalMass => (value, "kg"),
        TotalCount => (value, "each"),
        _ => null
    };

    /// <summary>Converts a setpoint rate to a canonical quantity per hectare.</summary>
    public static (decimal PerHectare, string Unit)? Rate(int ddi, long value) => ddi switch
    {
        // 0.01 mm³/m² per bit; 1 L/ha = 100 mm³/m².
        SetpointVolumePerArea => (value / 10_000m, "L"),
        // 1 mg/m² per bit; 1 kg/ha = 100 mg/m².
        SetpointMassPerArea => (value / 100m, "kg"),
        // 0.001 /m² per bit; 1 /m² = 10 000 /ha.
        SetpointCountPerArea => (value * 10m, "each"),
        _ => null
    };

    /// <summary>Encodes a canonical per-hectare rate (L, kg or each) as a setpoint DDI and raw value.</summary>
    public static (int Ddi, long Value)? EncodeRate(decimal perHectare, string canonicalUnit) => canonicalUnit switch
    {
        "L" => (SetpointVolumePerArea, (long)Math.Round(perHectare * 10_000m, MidpointRounding.AwayFromZero)),
        "kg" => (SetpointMassPerArea, (long)Math.Round(perHectare * 100m, MidpointRounding.AwayFromZero)),
        "each" => (SetpointCountPerArea, (long)Math.Round(perHectare / 10m, MidpointRounding.AwayFromZero)),
        _ => null
    };

    public static string Format(int ddi) => ddi.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
}
