using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.EquipmentAsset;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;
using EquipmentType = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentType;

/// <summary>
/// Maps John Deere JSON to the provider-neutral machinery records. Everything Deere-specific (field names, unit ids,
/// ring layout, operation names) stops here. Field names follow Deere's published OpenAPI documents; see
/// docs/connected-provider-configuration.md for the sources and what to re-check against the sandbox.
/// </summary>
public static class JohnDeereMapping
{
    private static readonly string[] OperationTypes = ["seeding", "application", "harvest", "tillage"];

    public static ProviderEquipmentValue? Equipment(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || item.Boolean("archived", false)) return null;
        string? id = Text(item, "principalId") ?? Text(item, "id") ?? Text(item, "ERID");
        if (id is null) return null;
        string? serial = Text(item, "serialNumber");
        string? model = Embedded(item, "model");
        string name = Text(item, "name") ?? model ?? serial ?? id;
        int? year = int.TryParse(Text(item, "modelYear"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
        string kind = $"{item.String("@type")} {Embedded(item, "type")} {Embedded(item, "isgType")}";
        string[] alternates = new[] { Text(item, "engineSerialNumber") }.OfType<string>().ToArray();
        return new ProviderEquipmentValue(id, name, Type(kind), Embedded(item, "make"), model, serial, year, alternates, Code(serial ?? id));
    }

    /// <summary>A machine that took part in a field operation (fieldOperationMachines entry).</summary>
    public static ProviderEquipmentValue? OperationMachine(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        string? vin = Text(item, "vin");
        string? id = Text(item, "machineId") ?? Text(item, "erid") ?? vin;
        if (id is null) return null;
        string? make = Text(item, "make") ?? Embedded(item, "make");
        string? model = Text(item, "model") ?? Embedded(item, "model");
        int? year = item.TryGetProperty("modelYear", out JsonElement value) && value.TryGetInt32(out int number) ? number
            : int.TryParse(Text(item, "modelYear"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
        return new ProviderEquipmentValue(id, Text(item, "name") ?? model ?? vin ?? id, Type(Text(item, "adaptMachineType") ?? string.Empty),
            make, model, vin, year, [], Code(vin ?? id));
    }

    /// <summary>The field's active boundary as a GeoJSON MultiPolygon, or null when the field has none.</summary>
    public static ProviderFieldBoundary? Boundary(JsonElement field)
    {
        if (field.ValueKind != JsonValueKind.Object || Text(field, "id") is not { } fieldId) return null;
        if (!field.TryGetProperty("activeBoundary", out JsonElement boundary) || boundary.ValueKind != JsonValueKind.Object) return null;
        if (boundary.Boolean("archived", false)) return null;
        string? geometry = MultiPolygon(boundary);
        if (geometry is null) return null;
        string boundaryId = Text(boundary, "id") ?? $"{fieldId}:active";
        decimal? area = Area(boundary, "area") ?? Area(boundary, "workableArea");
        return new ProviderFieldBoundary(boundaryId, fieldId, Text(field, "name") ?? fieldId, Text(boundary, "name"), geometry, area,
            Time(boundary, "modifiedTime"));
    }

    public static ProviderFieldOperationValue? Operation(JsonElement operation, string fieldId, string? fieldName,
        IReadOnlyList<ProviderEquipmentValue> machines)
    {
        if (operation.ValueKind != JsonValueKind.Object || Text(operation, "id") is not { } id) return null;
        string kind = (Text(operation, "fieldOperationType") ?? string.Empty).Trim().ToLowerInvariant();
        if (!OperationTypes.Contains(kind)) return null;
        DateTimeOffset? started = Time(operation, "startDate");
        if (started is null) return null;
        var warnings = new List<string>();
        var products = new List<ProviderOperationProduct>();
        decimal? area = null;
        JsonElement[] measurements = operation.TryGetProperty("measurementTypes", out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().ToArray() : [];
        JsonElement? result = kind switch
        {
            "seeding" => Measurement(measurements, "SeedingRateResult") ?? Measurement(measurements, "SeedingVarietiesResult"),
            "application" => Measurement(measurements, "ApplicationRateResult"),
            "harvest" => Measurement(measurements, "HarvestYieldResult") ?? Measurement(measurements, "HarvestWetMassResult"),
            _ => Measurement(measurements, "TillageDepthResult") ?? Measurement(measurements, "TillageSpeedResult")
        };
        if (result is { } measured)
        {
            area = Area(measured, "area");
            if (kind == "seeding")
            {
                JsonElement[] varieties = Array(measured, "varietyTotals");
                if (varieties.Length == 0) products.Add(Product(Text(operation, "cropName") ?? "Seed", measured, false, warnings));
                else products.AddRange(varieties.Select(variety => Product(Text(variety, "name") ?? "Seed", variety, false, warnings)));
            }
            else if (kind == "application")
            {
                JsonElement[] totals = Array(measured, "applicationProductTotals").SelectMany(total => Array(total, "productTotals") is { Length: > 0 } nested
                    ? nested : [total]).Concat(Array(measured, "productTotals")).ToArray();
                foreach (JsonElement total in totals.Where(total => !total.Boolean("carrier", false)))
                    products.Add(Product(Text(total, "name") ?? "Product", total, false, warnings));
                if (totals.Length == 0 && Product("Applied product", measured, false, warnings) is { Unit: not null } single) products.Add(single);
            }
            else if (kind == "harvest")
            {
                (decimal Value, string Unit)? total = Quantity(measured, "yield") ?? Quantity(measured, "wetMass");
                (decimal PerHectare, string Unit)? rate = Rate(measured, "averageYield");
                if (total is null && measured.TryGetProperty("yield", out _)) warnings.Add("Harvest yield is in a unit with no safe conversion (for example bushels) and was left out.");
                products.Add(new ProviderOperationProduct(Text(operation, "cropName") ?? "Harvest", total?.Value, rate?.Unit == total?.Unit ? rate?.PerHectare : null,
                    total?.Unit, true));
            }
        }
        else if (kind != "tillage") warnings.Add("The operation reported no result measurement; only its time and field were staged.");
        return new ProviderFieldOperationValue(id, char.ToUpperInvariant(kind[0]) + kind[1..], fieldId, fieldName, started.Value,
            Time(operation, "endDate"), area, Text(operation, "cropName"), products, machines, Time(operation, "modifiedTime"), warnings);
    }

    /// <summary>Machines embedded on the operation (fieldOperationMachines), if Deere included them.</summary>
    public static IReadOnlyList<ProviderEquipmentValue> EmbeddedMachines(JsonElement operation)
    {
        if (!operation.TryGetProperty("fieldOperationMachines", out JsonElement machines)) return [];
        IEnumerable<JsonElement> items = machines.ValueKind switch
        {
            JsonValueKind.Array => machines.EnumerateArray(),
            JsonValueKind.Object when machines.TryGetProperty("values", out JsonElement values) && values.ValueKind == JsonValueKind.Array => values.EnumerateArray(),
            JsonValueKind.Object => [machines],
            _ => []
        };
        return items.Select(OperationMachine).OfType<ProviderEquipmentValue>().ToArray();
    }

    /// <summary>One ISO 15143-3 (AEMP 2.0) fleet snapshot entry.</summary>
    public static ProviderRecord? Telemetry(JsonElement equipment)
    {
        if (equipment.ValueKind != JsonValueKind.Object) return null;
        JsonElement header = Property(equipment, "EquipmentHeader") ?? default;
        string? serial = header.ValueKind == JsonValueKind.Object ? Text(header, "PIN") ?? Text(header, "SerialNumber") : null;
        string? equipmentId = header.ValueKind == JsonValueKind.Object ? Text(header, "EquipmentID") : null;
        if (serial is null && equipmentId is null) return null;
        JsonElement? location = Property(equipment, "Location");
        JsonElement? hours = Property(equipment, "CumulativeOperatingHours");
        JsonElement? fuel = Property(equipment, "FuelRemaining");
        DateTimeOffset?[] times = [Stamp(location), Stamp(hours), Stamp(fuel)];
        if (times.Max() is not { } observed) return null;
        double? latitude = location is { } at && at.TryGetProperty("Latitude", out JsonElement lat) && lat.TryGetDouble(out double y) && Math.Abs(y) <= 90 ? y : null;
        double? longitude = location is { } at2 && at2.TryGetProperty("Longitude", out JsonElement lon) && lon.TryGetDouble(out double x) && Math.Abs(x) <= 180 ? x : null;
        decimal? engineHours = hours is { } h && h.TryGetProperty("Hour", out JsonElement hour) && hour.TryGetDecimal(out decimal value) && value >= 0 ? value : null;
        decimal? fuelPercent = fuel is { } f && f.TryGetProperty("Percent", out JsonElement percent) && percent.TryGetDecimal(out decimal remaining) ? remaining : null;
        string key = serial ?? equipmentId!;
        var normalized = new ProviderMachineTelemetryValue(null, serial, engineHours, fuelPercent, latitude is null || longitude is null ? null : latitude,
            latitude is null || longitude is null ? null : longitude, "reported");
        return new ProviderRecord($"aemp:{key}:{observed.UtcDateTime:yyyyMMddTHHmmssZ}", observed, null, equipment.GetRawText(), normalized);
    }

    private static ProviderOperationProduct Product(string name, JsonElement totals, bool output, List<string> warnings)
    {
        (decimal Value, string Unit)? total = Quantity(totals, "totalMaterial");
        (decimal PerHectare, string Unit)? rate = Rate(totals, "averageMaterial");
        if (total is null && totals.TryGetProperty("totalMaterial", out _))
            warnings.Add($"The total for '{name}' is in a unit with no safe conversion and was left out.");
        string? unit = total?.Unit ?? rate?.Unit;
        return new ProviderOperationProduct(name, total?.Value, rate is { } r && r.Unit == unit ? r.PerHectare : null, unit, output);
    }

    private static JsonElement? Measurement(JsonElement[] measurements, string name) =>
        measurements.Where(item => item.ValueKind == JsonValueKind.Object && Text(item, "measurementName") is { } value
            && value.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(item => (JsonElement?)item).FirstOrDefault();

    private static (decimal Value, string Unit)? Quantity(JsonElement item, string name) =>
        Property(item, name) is { } value ? DeereUnits.Quantity(Number(value), Text(value, "unitId") ?? Text(value, "unit")) : null;

    private static (decimal PerHectare, string Unit)? Rate(JsonElement item, string name) =>
        Property(item, name) is { } value ? DeereUnits.RatePerHectare(Number(value), Text(value, "unitId") ?? Text(value, "unit")) : null;

    private static decimal? Area(JsonElement item, string name) =>
        Property(item, name) is { } value ? DeereUnits.Hectares(Number(value), Text(value, "unitId") ?? Text(value, "unit")) : null;

    private static decimal? Number(JsonElement value)
    {
        foreach (string name in new[] { "value", "valueAsDouble" })
            if (value.TryGetProperty(name, out JsonElement number) && number.ValueKind == JsonValueKind.Number && number.TryGetDecimal(out decimal result)) return result;
        return null;
    }

    private static string? MultiPolygon(JsonElement boundary)
    {
        if (!boundary.TryGetProperty("multipolygons", out JsonElement polygons) || polygons.ValueKind != JsonValueKind.Array) return null;
        var multipolygon = new JsonArray();
        foreach (JsonElement polygon in polygons.EnumerateArray())
        {
            JsonElement[] rings = Array(polygon, "rings");
            JsonElement[] exterior = rings.Where(ring => !string.Equals(Text(ring, "type"), "interior", StringComparison.OrdinalIgnoreCase)).ToArray();
            JsonElement[] interior = rings.Where(ring => string.Equals(Text(ring, "type"), "interior", StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (JsonElement shell in exterior)
            {
                JsonArray? outer = Ring(shell);
                if (outer is null) continue;
                var parts = new JsonArray(outer);
                // Deere links holes to their shell by parentId; with a single shell every hole belongs to it.
                foreach (JsonElement hole in interior.Where(hole => exterior.Length == 1 || Text(hole, "parentId") == Text(shell, "id")))
                    if (Ring(hole) is { } inner) parts.Add(inner);
                multipolygon.Add(parts);
            }
        }
        return multipolygon.Count == 0 ? null : new JsonObject { ["type"] = "MultiPolygon", ["coordinates"] = multipolygon }.ToJsonString();
    }

    private static JsonArray? Ring(JsonElement ring)
    {
        var points = Array(ring, "points").Where(point => point.TryGetProperty("lat", out JsonElement lat) && lat.TryGetDouble(out _)
                && point.TryGetProperty("lon", out JsonElement lon) && lon.TryGetDouble(out _))
            .Select(point => (Lon: point.GetProperty("lon").GetDouble(), Lat: point.GetProperty("lat").GetDouble()))
            .Where(point => Math.Abs(point.Lat) <= 90 && Math.Abs(point.Lon) <= 180).ToList();
        if (points.Count > 0 && points[0] != points[^1]) points.Add(points[0]);
        if (points.Count < 4) return null;
        return new JsonArray(points.Select(point => (JsonNode)new JsonArray(point.Lon, point.Lat)).ToArray());
    }

    private static EquipmentType Type(string text)
    {
        string value = text.ToLowerInvariant();
        if (value.Contains("combine") || value.Contains("harvest") || value.Contains("forage")) return EquipmentType.Harvester;
        if (value.Contains("tractor")) return EquipmentType.Tractor;
        if (value.Contains("implement") || value.Contains("planter") || value.Contains("seeder") || value.Contains("drill") || value.Contains("tillage"))
            return EquipmentType.Implement;
        if (value.Contains("sprayer") || value.Contains("truck") || value.Contains("vehicle") || value.Contains("gator")) return EquipmentType.Vehicle;
        return EquipmentType.Other;
    }

    private static string Code(string value) => $"JD-{(value.Length > 12 ? value[^12..] : value)}";

    private static string? Embedded(JsonElement item, string name) => Property(item, name) is { } value
        ? value.ValueKind == JsonValueKind.String ? value.GetString() : Text(value, "name") : null;

    private static JsonElement? Property(JsonElement item, string name)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        if (item.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.Object or JsonValueKind.String) return value;
        foreach (JsonProperty property in item.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.String)
                return property.Value;
        return null;
    }

    private static JsonElement[] Array(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray() : [];

    /// <summary>A string or number property as trimmed text.</summary>
    internal static string? Text(JsonElement item, string name)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty(name, out JsonElement value)) return null;
        string? text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static DateTimeOffset? Time(JsonElement item, string name) =>
        DateTimeOffset.TryParse(Text(item, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value)
            ? value.ToUniversalTime() : null;

    private static DateTimeOffset? Stamp(JsonElement? item) => item is { } value ? Time(value, "datetime") ?? Time(value, "Datetime") : null;
}
