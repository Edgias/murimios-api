using EdgIQ.MurimiOS.Domain.EquipmentAsset;

namespace EdgIQ.MurimiOS.Application.Common.Abstractions;
using EquipmentType = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentType;

// Provider-neutral machinery records produced by vendor adapters (John Deere first, CNH next). Units and coordinate
// systems are already canonical here: WGS 84 longitude/latitude, hectares, and L, kg or each for quantities.

/// <summary>A machine or implement in the provider's equipment list. Matched to local equipment by link or serial.</summary>
public sealed record ProviderEquipmentValue(
    string ExternalId,
    string Name,
    EquipmentType Type,
    string? Manufacturer,
    string? Model,
    string? SerialNumber,
    int? ModelYear,
    IReadOnlyList<string> AlternateSerials,
    string SuggestedCode) : ProviderNormalizedRecord;

/// <summary>One page of provider field boundaries, offered together as a single geospatial import preview.</summary>
public sealed record ProviderFieldBoundarySetValue(IReadOnlyList<ProviderFieldBoundary> Boundaries) : ProviderNormalizedRecord;

/// <summary>A provider field boundary as a GeoJSON MultiPolygon geometry in WGS 84.</summary>
public sealed record ProviderFieldBoundary(
    string ExternalBoundaryId,
    string ExternalFieldId,
    string FieldName,
    string? BoundaryName,
    string GeoJsonGeometry,
    decimal? AreaHectares,
    DateTimeOffset? ModifiedAt);

/// <summary>A completed field operation, staged for review as an imported task file.</summary>
public sealed record ProviderFieldOperationValue(
    string ExternalOperationId,
    string OperationType,
    string ExternalFieldId,
    string? FieldName,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    decimal? AreaHectares,
    string? CropName,
    IReadOnlyList<ProviderOperationProduct> Products,
    IReadOnlyList<ProviderEquipmentValue> Machines,
    DateTimeOffset? ModifiedAt,
    IReadOnlyList<string> Warnings) : ProviderNormalizedRecord;

/// <summary>
/// A product used (or, for harvest, produced) in an operation. Quantities are canonical: L, kg or each, rates per hectare.
/// Null quantities mean the provider reported none or in a unit that has no safe conversion.
/// </summary>
public sealed record ProviderOperationProduct(string Name, decimal? TotalQuantity, decimal? RatePerHectare, string? Unit, bool IsOutput);

/// <summary>A machine telemetry snapshot (location, engine hours, fuel) keyed by provider equipment id and serial.</summary>
public sealed record ProviderMachineTelemetryValue(
    string? ExternalEquipmentId,
    string? SerialNumber,
    decimal? EngineHours,
    decimal? FuelLevelPercent,
    double? Latitude,
    double? Longitude,
    string State) : ProviderNormalizedRecord;
