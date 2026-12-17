using EdgIQ.MurimiOS.Domain.EquipmentAsset;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Machinery;
using EquipmentType = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentType;

/// <summary>Classifies a vendor's machine type text (for example "Tractor", "COMBINES", "Planter") into the platform's equipment types.</summary>
public static class MachineryEquipmentTypes
{
    public static EquipmentType FromText(string? text)
    {
        string value = (text ?? string.Empty).ToLowerInvariant();
        if (value.Contains("combine") || value.Contains("harvest") || value.Contains("forage")) return EquipmentType.Harvester;
        if (value.Contains("tractor")) return EquipmentType.Tractor;
        if (value.Contains("implement") || value.Contains("planter") || value.Contains("seeder") || value.Contains("drill") || value.Contains("tillage"))
            return EquipmentType.Implement;
        if (value.Contains("sprayer") || value.Contains("truck") || value.Contains("vehicle") || value.Contains("gator")) return EquipmentType.Vehicle;
        return EquipmentType.Other;
    }
}
