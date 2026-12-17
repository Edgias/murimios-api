using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Machinery;

/// <summary>
/// One equipment entry of an ISO 15143-3 (AEMP 2.0) fleet or equipment snapshot, reduced to the elements MurimiOS
/// uses. Each reading keeps its own <c>datetime</c>, because snapshot elements are reported at different times.
/// </summary>
public sealed record Iso15143Equipment(
    string? OemName,
    string? Model,
    string? EquipmentId,
    string? SerialNumber,
    string? Pin,
    string? Vin,
    DateTimeOffset? LocationAt,
    double? Latitude,
    double? Longitude,
    DateTimeOffset? OperatingHoursAt,
    decimal? OperatingHours,
    DateTimeOffset? FuelRemainingAt,
    decimal? FuelRemainingPercent,
    string PayloadJson)
{
    /// <summary>The machine's serial for matching: PIN, then serial number, then VIN.</summary>
    public string? Serial => Pin ?? SerialNumber ?? Vin;
}

/// <summary>One page of an ISO 15143-3 fleet snapshot and the link to the next page, if any.</summary>
public sealed record Iso15143FleetPage(IReadOnlyList<Iso15143Equipment> Equipment, string? NextHref);

/// <summary>
/// Reads ISO 15143-3 (AEMP 2.0) fleet snapshots in either serialisation vendors use: the standard's XML (CNH
/// FieldOps) or its JSON rendering (John Deere). Element names are matched without namespace and without case,
/// because vendors differ (<c>Latitude</c> versus <c>latitude</c>). XML DTDs are refused and size is bounded.
/// </summary>
public static class Iso15143FleetReader
{
    public const int MaximumBytes = 20_971_520;

    /// <summary>Reads a response body, choosing XML or JSON from its first non-blank character.</summary>
    public static Iso15143FleetPage Read(string body)
    {
        string text = body.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (text.Length == 0) return new([], null);
        if (text.Length > MaximumBytes)
            throw new ProviderAdapterException("iso15143_snapshot_too_large", "The ISO 15143-3 snapshot exceeds 20 MiB.", false);
        if (text[0] == '<') return FromXml(text);
        try { return FromJson(JsonSerializer.Deserialize<JsonElement>(text)); }
        catch (JsonException exception)
        {
            throw new ProviderAdapterException("iso15143_snapshot_invalid", "The ISO 15143-3 snapshot is not valid JSON or XML.", false,
                innerException: exception);
        }
    }

    public static Iso15143FleetPage FromJson(JsonElement page)
    {
        JsonElement fleet = Child(page, "Fleet") is { ValueKind: JsonValueKind.Object } wrapped ? wrapped : page;
        JsonElement[] equipment = Child(fleet, "Equipment") is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().ToArray() : [];
        string? next = null;
        if (Child(fleet, "Links") is { ValueKind: JsonValueKind.Array } links)
            foreach (JsonElement link in links.EnumerateArray())
                if (Text(link, "rel") is { } rel && rel.Equals("next", StringComparison.OrdinalIgnoreCase) && Text(link, "href") is { } href)
                    next = href;
        return new(equipment.Select(Equipment).OfType<Iso15143Equipment>().ToArray(), next);
    }

    /// <summary>One JSON equipment entry, or null when it is not an object.</summary>
    public static Iso15143Equipment? Equipment(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        JsonElement header = Child(item, "EquipmentHeader") ?? default;
        JsonElement? location = Child(item, "Location");
        JsonElement? hours = Child(item, "CumulativeOperatingHours");
        JsonElement? fuel = Child(item, "FuelRemaining");
        return new Iso15143Equipment(Text(header, "OEMName"), Text(header, "Model"), Text(header, "EquipmentID"), Text(header, "SerialNumber"),
            Text(header, "PIN"), Text(header, "VIN"),
            Time(location, "datetime"), Number(location, "Latitude") is { } lat ? (double)lat : null,
            Number(location, "Longitude") is { } lon ? (double)lon : null,
            Time(hours, "datetime"), Number(hours, "Hour"), Time(fuel, "datetime"), Number(fuel, "Percent"), item.GetRawText());
    }

    public static Iso15143FleetPage FromXml(string xml)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumBytes, IgnoreComments = true
            });
            document = XDocument.Load(reader);
        }
        catch (XmlException exception)
        {
            throw new ProviderAdapterException("iso15143_snapshot_invalid", "The ISO 15143-3 snapshot is not valid XML.", false, innerException: exception);
        }
        XElement? root = document.Root;
        if (root is null) return new([], null);
        XElement fleet = Named(root, "Fleet") ? root : Child(root, "Fleet") ?? root;
        string? next = fleet.Elements().Where(x => Named(x, "Links"))
            .Where(x => Value(x, "rel")?.Equals("next", StringComparison.OrdinalIgnoreCase) == true)
            .Select(x => Value(x, "href")).FirstOrDefault(x => x is not null);
        IEnumerable<XElement> entries = Named(fleet, "Equipment") ? [fleet] : fleet.Elements().Where(x => Named(x, "Equipment"));
        return new(entries.Select(Equipment).ToArray(), next);
    }

    private static Iso15143Equipment Equipment(XElement item)
    {
        XElement? header = Child(item, "EquipmentHeader");
        XElement? location = Child(item, "Location");
        XElement? hours = Child(item, "CumulativeOperatingHours");
        XElement? fuel = Child(item, "FuelRemaining");
        var equipment = new Iso15143Equipment(Value(header, "OEMName"), Value(header, "Model"), Value(header, "EquipmentID"),
            Value(header, "SerialNumber"), Value(header, "PIN"), Value(header, "VIN"),
            Time(location), Number(location, "Latitude") is { } lat ? (double)lat : null, Number(location, "Longitude") is { } lon ? (double)lon : null,
            Time(hours), Number(hours, "Hour"), Time(fuel), Number(fuel, "Percent"), string.Empty);
        // XML has no JSON form to keep, so the raw payload is the parsed entry itself.
        return equipment with { PayloadJson = JsonSerializer.Serialize(equipment with { PayloadJson = string.Empty }) };
    }

    private static bool Named(XElement element, string name) => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static XElement? Child(XElement? element, string name) => element?.Elements().FirstOrDefault(x => Named(x, name));

    private static string? Value(XElement? element, string name)
    {
        if (element is null) return null;
        string? text = Child(element, name)?.Value ?? element.Attributes().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static decimal? Number(XElement? element, string name) =>
        decimal.TryParse(Value(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value) ? value : null;

    private static DateTimeOffset? Time(XElement? element) => ParseTime(Value(element, "datetime"));

    private static JsonElement? Child(JsonElement item, string name)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        if (item.TryGetProperty(name, out JsonElement exact)) return exact;
        foreach (JsonProperty property in item.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return null;
    }

    private static string? Text(JsonElement item, string name)
    {
        string? text = Child(item, name) switch
        {
            { ValueKind: JsonValueKind.String } value => value.GetString(),
            { ValueKind: JsonValueKind.Number } value => value.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static decimal? Number(JsonElement? item, string name) => item is { } value ? Child(value, name) switch
    {
        { ValueKind: JsonValueKind.Number } number when number.TryGetDecimal(out decimal result) => result,
        { ValueKind: JsonValueKind.String } text when decimal.TryParse(text.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) => parsed,
        _ => null
    } : null;

    private static DateTimeOffset? Time(JsonElement? item, string name) => item is { } value ? ParseTime(Text(value, name)) : null;

    private static DateTimeOffset? ParseTime(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value) ? value.ToUniversalTime() : null;
}

/// <summary>
/// The one ISO 15143-3 telemetry mapping shared by every machinery connector: the latest of the snapshot's reading
/// times becomes the observation time, out-of-range coordinates and negative hours are dropped, and the record id is
/// <c>aemp:{serial}:{time}</c> so the same snapshot never creates a second telemetry record.
/// </summary>
public static class Iso15143TelemetryMapper
{
    /// <summary>
    /// Maps one snapshot entry. <paramref name="externalEquipmentId"/> is the provider's own equipment id when the
    /// connector links equipment by it (CNH links by VIN); otherwise equipment is matched by serial.
    /// </summary>
    public static ProviderRecord? ToRecord(Iso15143Equipment equipment, string? externalEquipmentId = null)
    {
        string? key = equipment.Serial ?? equipment.EquipmentId;
        if (key is null) return null;
        DateTimeOffset?[] times = [equipment.LocationAt, equipment.OperatingHoursAt, equipment.FuelRemainingAt];
        if (times.Max() is not { } observed) return null;
        bool located = equipment.Latitude is { } lat && Math.Abs(lat) <= 90 && equipment.Longitude is { } lon && Math.Abs(lon) <= 180;
        decimal? hours = equipment.OperatingHours is >= 0 ? equipment.OperatingHours : null;
        decimal? fuel = equipment.FuelRemainingPercent is >= 0 and <= 100 ? equipment.FuelRemainingPercent : null;
        var normalized = new ProviderMachineTelemetryValue(externalEquipmentId, equipment.Serial, hours, fuel,
            located ? equipment.Latitude : null, located ? equipment.Longitude : null, "reported");
        return new ProviderRecord($"aemp:{key}:{observed.UtcDateTime:yyyyMMddTHHmmssZ}", observed, null, equipment.PayloadJson, normalized);
    }
}
