using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.Machinery;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;

/// <summary>
/// Maps CNH FieldOps JSON to the provider-neutral machinery records. Field names follow CNH's published FieldOps
/// OpenAPI document (version 1.0.0); see docs/connected-provider-configuration.md for what to re-check in staging.
/// Telemetry is not mapped here: it goes through the shared <see cref="Iso15143TelemetryMapper"/>.
/// </summary>
public static class CnhMapping
{
    private static readonly Dictionary<string, string> Brands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CSAG"] = "Case IH", ["CASEIH"] = "Case IH", ["CASE IH"] = "Case IH", ["NHAG"] = "New Holland", ["NEW HOLLAND"] = "New Holland",
        ["STAG"] = "STEYR", ["STGR"] = "STEYR", ["STEYR"] = "STEYR", ["CSCE"] = "CASE", ["NHCE"] = "New Holland Construction"
    };

    /// <summary>A vehicle from <c>GET /equipment</c>. CNH identifies vehicles by VIN, so the VIN is the provider id.</summary>
    public static ProviderEquipmentValue? Equipment(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || Vin(Text(item, "vin")) is not { } vin) return null;
        string? model = Text(item, "model");
        string? brand = Text(item, "brand");
        string kind = $"{Text(item, "productLine")} {Text(item, "productType")}";
        return new ProviderEquipmentValue(vin, Text(item, "nickName") ?? model ?? vin, MachineryEquipmentTypes.FromText(kind),
            brand is null ? null : Brands.GetValueOrDefault(brand.Trim()) ?? brand, model, vin, null, [], Code(vin));
    }

    /// <summary>The vehicle named on an operation, for operations whose vehicle has not been synced as equipment yet.</summary>
    public static ProviderEquipmentValue? OperationVehicle(string? vinText) =>
        Vin(vinText) is { } vin ? new ProviderEquipmentValue(vin, $"CNH {vin}", MachineryEquipmentTypes.FromText(null), null, null, vin, null, [], Code(vin)) : null;

    /// <summary>
    /// A field's boundary set as a GeoJSON MultiPolygon: each OUTER boundary is a polygon and each INNER boundary
    /// (passable or not, both are excluded from the worked area) becomes a hole of the outer boundary that holds it.
    /// <paramref name="details"/> are the single-boundary GeoJSON responses; area is reported in square metres.
    /// </summary>
    public static ProviderFieldBoundary? Boundary(string fieldId, string fieldName, IReadOnlyList<JsonElement> details)
    {
        var outers = new List<(JsonElement Item, List<double[]>[] Rings)>();
        var inners = new List<List<double[]>>();
        foreach (JsonElement detail in details)
        {
            List<double[]>[] polygons = Rings(detail);
            if (polygons.Length == 0) continue;
            if (string.Equals(Text(detail, "boundaryType"), "INNER", StringComparison.OrdinalIgnoreCase)) inners.AddRange(polygons);
            else outers.Add((detail, polygons));
        }
        if (outers.Count == 0) return null;
        var shells = outers.SelectMany(outer => outer.Rings).Select(ring => new List<List<double[]>> { ring }).ToList();
        foreach (List<double[]> hole in inners)
        {
            List<List<double[]>>? owner = shells.Count == 1 ? shells[0] : shells.FirstOrDefault(shell => Contains(shell[0], hole[0]));
            owner?.Add(hole);
        }
        var coordinates = new JsonArray(shells.Select(polygon => (JsonNode)new JsonArray(polygon
            .Select(ring => (JsonNode)new JsonArray(ring.Select(point => (JsonNode)new JsonArray(point[0], point[1])).ToArray())).ToArray())).ToArray());
        string geometry = new JsonObject { ["type"] = "MultiPolygon", ["coordinates"] = coordinates }.ToJsonString();
        // Worked area: outer areas less inner areas. Unknown when any outer boundary reports no area.
        decimal?[] outerAreas = outers.Select(x => Number(x.Item, "area")).ToArray();
        decimal innerArea = details.Where(x => string.Equals(Text(x, "boundaryType"), "INNER", StringComparison.OrdinalIgnoreCase))
            .Sum(x => Number(x, "area") ?? 0m);
        decimal? hectares = outerAreas.All(x => x is not null)
            ? Math.Round(Math.Max(0m, outerAreas.Sum(x => x!.Value) - innerArea) / 10_000m, 6) : null;
        string boundaryId = string.Join('+', outers.Select(x => Text(x.Item, "boundaryId") ?? Text(x.Item, "id")).OfType<string>().Order(StringComparer.Ordinal));
        DateTimeOffset? modified = details.Select(x => Time(x, "modifiedDate")).Max();
        return new ProviderFieldBoundary(boundaryId.Length == 0 ? $"{fieldId}:boundary" : boundaryId, fieldId, fieldName, null, geometry,
            hectares, modified);
    }

    /// <summary>
    /// Maps an <c>operationsByVehicle</c> item. CNH reports the operation's type, crop, times, fields and vehicle;
    /// worked area and product totals live in the operation's file and are added from <paramref name="totals"/>.
    /// Returns null for operation types MurimiOS does not stage, for deletions, and for operations without a field.
    /// </summary>
    public static ProviderFieldOperationValue? Operation(JsonElement item, IsoXmlOperationTotals? totals, IEnumerable<string> fileWarnings)
    {
        if (item.ValueKind != JsonValueKind.Object || Text(item, "id") is not { } id) return null;
        if (Text(item, "action") is { } action && action.Equals("delete", StringComparison.OrdinalIgnoreCase)) return null;
        string? type = OperationType(Text(item, "operationType"));
        DateTimeOffset? started = Time(item, "startDate");
        string[] fields = item.TryGetProperty("fieldIds", out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).ToArray() : [];
        if (type is null || started is null || fields.Length == 0) return null;
        var warnings = new List<string>(fileWarnings);
        if (fields.Length > 1) warnings.Add($"CNH lists {fields.Length} fields for this operation; it was staged against the first ({fields[0]}).");
        warnings.AddRange(totals?.Warnings ?? []);
        IReadOnlyList<ProviderOperationProduct> products = totals?.Products ?? [];
        if (type == "Harvest") products = products.Select(x => x with { IsOutput = true }).ToArray();
        ProviderEquipmentValue[] machines = OperationVehicle(Text(item, "vin")) is { } vehicle ? [vehicle] : [];
        return new ProviderFieldOperationValue(id, type, fields[0], null, started.Value, Time(item, "endDate"), totals?.AreaHectares,
            Text(item, "crop"), products, machines, Time(item, "modifiedDate"), warnings);
    }

    /// <summary>CNH operation names (for example Planting, Spraying, Harvest) to the four staged types, or null.</summary>
    public static string? OperationType(string? text)
    {
        string value = (text ?? string.Empty).ToLowerInvariant();
        if (value.Contains("plant") || value.Contains("seed") || value.Contains("drill")) return "Seeding";
        if (value.Contains("harvest")) return "Harvest";
        if (value.Contains("till") || value.Contains("cultivat") || value.Contains("plough") || value.Contains("plow")) return "Tillage";
        if (value.Contains("spray") || value.Contains("applic") || value.Contains("fertili") || value.Contains("spread")
            || value.Contains("crop protection") || value.Contains("manure")) return "Application";
        return null;
    }

    /// <summary>
    /// Outer rings of a GeoJSON Polygon or MultiPolygon, closed and limited to valid WGS 84 positions. CNH's
    /// documented example gives a Polygon's coordinates as a single list of positions, so that shape is accepted too.
    /// </summary>
    internal static List<double[]>[] Rings(JsonElement detail)
    {
        if (!detail.TryGetProperty("coordinates", out JsonElement coordinates) || coordinates.ValueKind != JsonValueKind.Array) return [];
        int depth = Depth(coordinates);
        IEnumerable<JsonElement> rings = depth switch
        {
            2 => [coordinates],
            3 => coordinates.EnumerateArray().Take(1),
            4 => coordinates.EnumerateArray().Select(polygon => polygon.EnumerateArray().FirstOrDefault()),
            _ => []
        };
        return rings.Select(Ring).OfType<List<double[]>>().ToArray();
    }

    private static int Depth(JsonElement value)
    {
        int depth = 0;
        while (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0) { depth++; value = value[0]; }
        return value.ValueKind == JsonValueKind.Number ? depth : 0;
    }

    private static List<double[]>? Ring(JsonElement ring)
    {
        if (ring.ValueKind != JsonValueKind.Array) return null;
        var points = ring.EnumerateArray().Where(point => point.ValueKind == JsonValueKind.Array && point.GetArrayLength() >= 2
                && point[0].TryGetDouble(out double lon) && point[1].TryGetDouble(out double lat) && Math.Abs(lon) <= 180 && Math.Abs(lat) <= 90)
            .Select(point => new[] { point[0].GetDouble(), point[1].GetDouble() }).ToList();
        if (points.Count > 0 && (points[0][0] != points[^1][0] || points[0][1] != points[^1][1])) points.Add(points[0]);
        return points.Count < 4 ? null : points;
    }

    /// <summary>Ray-casting point-in-ring test, used to give each inner boundary to its outer boundary.</summary>
    private static bool Contains(List<double[]> ring, double[] point)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i][1] > point[1]) != (ring[j][1] > point[1])
                && point[0] < (ring[j][0] - ring[i][0]) * (point[1] - ring[i][1]) / (ring[j][1] - ring[i][1]) + ring[i][0])
                inside = !inside;
        return inside;
    }

    private static string? Vin(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().ToUpperInvariant();

    private static string Code(string vin) => $"CNH-{(vin.Length > 12 ? vin[^12..] : vin)}";

    /// <summary>The array under <paramref name="name"/>, or the root when it is itself an array.</summary>
    internal static JsonElement[] Items(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray()
        : root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray() : [];

    /// <summary>The href of the first link with this <c>rel</c> in a <c>links</c> array.</summary>
    internal static string? Link(JsonElement page, string rel)
    {
        foreach (string name in new[] { "links", "Links" })
            if (page.ValueKind == JsonValueKind.Object && page.TryGetProperty(name, out JsonElement links) && links.ValueKind == JsonValueKind.Array)
                foreach (JsonElement link in links.EnumerateArray())
                    if (Text(link, "rel") is { } value && value.Equals(rel, StringComparison.OrdinalIgnoreCase)) return Text(link, "href");
        return null;
    }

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

    private static decimal? Number(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDecimal(out decimal number) ? number : null;

    private static DateTimeOffset? Time(JsonElement item, string name) =>
        DateTimeOffset.TryParse(Text(item, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value)
            ? value.ToUniversalTime() : null;
}
