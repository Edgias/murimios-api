using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.Common.Machinery;

/// <summary>The supported subset of an ISO 11783-10 TASKDATA set.</summary>
public sealed record IsoXmlTaskData(
    int VersionMajor,
    int VersionMinor,
    string? ManagementSoftware,
    string? TaskController,
    IReadOnlyList<IsoXmlPartfield> Partfields,
    IReadOnlyList<IsoXmlProduct> Products,
    IReadOnlyList<IsoXmlTask> Tasks,
    IReadOnlyDictionary<string, Guid> Links,
    IReadOnlyList<string> SkippedBinaryFiles);

public sealed record IsoXmlPartfield(string Id, string? Code, string Designator, long? AreaSquareMetres,
    MultiPolygon? Boundary);

public sealed record IsoXmlProduct(string Id, string Designator);

public sealed record IsoXmlTask(
    string Id,
    string Designator,
    int? Status,
    string? PartfieldId,
    IReadOnlyList<IsoXmlProductAllocation> Allocations,
    IReadOnlyList<IsoXmlTreatmentZone> TreatmentZones,
    int? DefaultTreatmentZoneCode,
    IReadOnlyList<IsoXmlTimeRecord> Times,
    IReadOnlyList<string> TimeLogs);

public sealed record IsoXmlProductAllocation(string ProductId, int? QuantityDdi, long? QuantityValue,
    int? TransferMode, string? DeviceElementId);

public sealed record IsoXmlTreatmentZone(int Code, string? Designator, IReadOnlyList<IsoXmlProcessValue> Values);

public sealed record IsoXmlProcessValue(int Ddi, long Value, string? ProductId);

/// <summary>A TIM element. Type 4 is "effective" (work done). Values are data log values at the end of the period.</summary>
public sealed record IsoXmlTimeRecord(IsoXmlTimestamp Start, IsoXmlTimestamp? Stop, long? DurationSeconds, int Type,
    IReadOnlyList<IsoXmlDataLogValue> Values);

public sealed record IsoXmlDataLogValue(int Ddi, long Value, string? DeviceElementId);

/// <summary>An xs:dateTime value. ISOXML producers often omit the offset; the caller resolves it in the farm time zone.</summary>
public sealed record IsoXmlTimestamp(DateTime Value, TimeSpan? Offset)
{
    public DateTimeOffset Resolve(TimeZoneInfo fallbackZone) => Offset is { } offset
        ? new DateTimeOffset(DateTime.SpecifyKind(Value, DateTimeKind.Unspecified), offset)
        : new DateTimeOffset(DateTime.SpecifyKind(Value, DateTimeKind.Unspecified),
            fallbackZone.GetUtcOffset(DateTime.SpecifyKind(Value, DateTimeKind.Unspecified)));
}

public sealed class IsoXmlParseException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
