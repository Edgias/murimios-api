using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Imports;
using EdgIQ.MurimiOS.Domain.AuditEvent;
using EdgIQ.MurimiOS.Domain.EquipmentAsset;
using EdgIQ.MurimiOS.Domain.GeospatialImportJob;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;
using EdgIQ.MurimiOS.Domain.MachineryTelemetryRecord;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Machinery;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using EquipmentAsset = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentAsset;
using EquipmentStatus = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentStatus;
using GeospatialImportFeature = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportFeature;
using GeospatialImportFormat = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportFormat;
using GeospatialImportJob = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportJob;
using MachineryTaskFile = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskFile;
using MachineryTelemetryRecord = global::EdgIQ.MurimiOS.Domain.MachineryTelemetryRecord.MachineryTelemetryRecord;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using ProviderEntityLink = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.ProviderEntityLink;

/// <summary>Where a provider record came from, for links, audit and ingestion lineage.</summary>
public sealed record ProviderSyncSource(Guid ConnectionId, string ProviderCode, Guid FeedId, Guid FarmId, Guid IngestionRecordId,
    string ExternalRecordId, string PayloadSha256, DateTimeOffset ObservedAt);

/// <summary>Processed, or rejected with a code and reason recorded on the ingestion record.</summary>
public sealed record ProviderRecordOutcome(bool Processed, string? Code = null, string? Message = null)
{
    public static readonly ProviderRecordOutcome Done = new(true);
    public static ProviderRecordOutcome Rejected(string code, string message) => new(false, code, message);
}

/// <summary>
/// Writes provider-neutral machinery records (task 20) into MurimiOS:
/// equipment is matched by link or serial number and never duplicated; field boundaries are offered as a geospatial
/// import preview and never applied; completed operations are staged as imported ISOXML task files for the task 13
/// review and apply flow; telemetry becomes machinery telemetry records. Every provider object keeps its provider id
/// and content hash in <see cref="ProviderEntityLink"/>, so a re-sync creates nothing and a correction is recognised.
/// Changes are tracked on the caller's context; the caller saves.
/// </summary>
public sealed class ProviderMachineryRecorder(IPlatformDbContext db, IMediaStorage storage, GeospatialImportParser parser,
    ITenantContext tenant)
{
    public const string EquipmentResource = "equipment";
    public const string BoundaryResource = "boundary";
    public const string OperationResource = "field_operation";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ProviderRecordOutcome> RecordAsync(ProviderSyncSource source, ProviderNormalizedRecord value, DateTimeOffset now,
        CancellationToken cancellationToken) => value switch
    {
        ProviderEquipmentValue equipment => await EquipmentAsync(source, equipment, now, cancellationToken) is not null
            ? ProviderRecordOutcome.Done
            : ProviderRecordOutcome.Rejected("equipment_invalid", "The provider equipment has no usable name."),
        ProviderMachineTelemetryValue telemetry => await TelemetryAsync(source, telemetry, now, cancellationToken),
        ProviderFieldBoundarySetValue boundaries => await BoundariesAsync(source, boundaries, now, cancellationToken),
        ProviderFieldOperationValue operation => await OperationAsync(source, operation, now, cancellationToken),
        _ => ProviderRecordOutcome.Rejected("normalized_target_invalid", "The provider record is not a machinery record.")
    };

    public static bool Handles(ProviderNormalizedRecord value) =>
        value is ProviderEquipmentValue or ProviderMachineTelemetryValue or ProviderFieldBoundarySetValue or ProviderFieldOperationValue;

    /// <summary>Returns the local equipment id, creating the equipment only when no link or serial match exists.</summary>
    private async Task<Guid?> EquipmentAsync(ProviderSyncSource source, ProviderEquipmentValue value, DateTimeOffset now, CancellationToken ct)
    {
        string sha = Hash(value with { SuggestedCode = string.Empty });
        ProviderEntityLink? link = await FindLinkAsync(source.ConnectionId, EquipmentResource, value.ExternalId, ct);
        if (link is not null && await db.EquipmentAssets.AnyAsync(x => x.Id == link.LocalEntityId && x.FarmId == source.FarmId, ct))
        {
            if (link.Matches(sha)) link.Touch(now); else link.Relink(nameof(EquipmentAsset), link.LocalEntityId, sha, now);
            return link.LocalEntityId;
        }
        string[] serials = new[] { value.SerialNumber }.Concat(value.AlternateSerials).Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim().ToUpperInvariant()).Distinct().ToArray();
        EquipmentAsset? match = null;
        if (serials.Length > 0)
            match = db.EquipmentAssets.Local.FirstOrDefault(x => x.FarmId == source.FarmId && x.Status != EquipmentStatus.Retired
                    && x.SerialNumber is not null && serials.Contains(x.SerialNumber.ToUpperInvariant()))
                ?? await db.EquipmentAssets.FirstOrDefaultAsync(x => x.FarmId == source.FarmId && x.Status != EquipmentStatus.Retired
                    && x.SerialNumber != null && serials.Contains(x.SerialNumber.ToUpper()), ct);
        if (match is null)
        {
            string name = Truncate(value.Name, 200);
            if (name.Length == 0) return null;
            match = new EquipmentAsset(Guid.NewGuid(), source.FarmId, await UniqueCodeAsync(source.FarmId, value.SuggestedCode, ct), name,
                value.Type, Optional(value.Manufacturer, 120), Optional(value.Model, 120), Optional(value.SerialNumber, 160),
                value.ModelYear is >= 1900 and <= 2200 ? value.ModelYear : null);
            db.EquipmentAssets.Add(match);
            AddEvent(source, "EquipmentSyncedFromProvider", nameof(EquipmentAsset), match.Id, new
            {
                match.Id, match.Code, match.Name, match.SerialNumber, source.ProviderCode, ExternalId = value.ExternalId
            }, now);
        }
        if (link is null)
            db.ProviderEntityLinks.Add(new ProviderEntityLink(Guid.NewGuid(), source.ConnectionId, EquipmentResource, value.ExternalId,
                nameof(EquipmentAsset), match.Id, sha, now));
        else link.Relink(nameof(EquipmentAsset), match.Id, sha, now);
        return match.Id;
    }

    private async Task<ProviderRecordOutcome> TelemetryAsync(ProviderSyncSource source, ProviderMachineTelemetryValue value, DateTimeOffset now,
        CancellationToken ct)
    {
        Guid? equipmentId = null;
        if (!string.IsNullOrWhiteSpace(value.ExternalEquipmentId)
            && await FindLinkAsync(source.ConnectionId, EquipmentResource, value.ExternalEquipmentId, ct) is { } link)
            equipmentId = link.LocalEntityId;
        if (equipmentId is null && !string.IsNullOrWhiteSpace(value.SerialNumber))
        {
            string serial = value.SerialNumber.Trim().ToUpperInvariant();
            equipmentId = await db.EquipmentAssets.Where(x => x.FarmId == source.FarmId && x.Status != EquipmentStatus.Retired
                && x.SerialNumber != null && x.SerialNumber.ToUpper() == serial).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        }
        if (equipmentId is null || !await db.EquipmentAssets.AnyAsync(x => x.Id == equipmentId && x.FarmId == source.FarmId, ct))
            return ProviderRecordOutcome.Rejected("equipment_missing",
                $"No equipment on the farm matches provider machine '{value.ExternalEquipmentId ?? value.SerialNumber}'. Sync equipment first.");
        if (await db.MachineryTelemetry.AnyAsync(x => x.EquipmentId == equipmentId && x.ExternalRecordId == source.ExternalRecordId, ct))
            return ProviderRecordOutcome.Done;
        db.MachineryTelemetry.Add(new MachineryTelemetryRecord(Guid.NewGuid(), source.FarmId, equipmentId.Value, null, source.ObservedAt, now,
            value.EngineHours, null, value.FuelLevelPercent is { } fuel ? Math.Clamp(fuel, 0, 100) : null, Truncate(value.State, 60),
            value.Latitude, value.Longitude, source.ExternalRecordId, source.PayloadSha256, source.IngestionRecordId));
        return ProviderRecordOutcome.Done;
    }

    private async Task<ProviderRecordOutcome> BoundariesAsync(ProviderSyncSource source, ProviderFieldBoundarySetValue value, DateTimeOffset now,
        CancellationToken ct)
    {
        var changed = new List<(ProviderFieldBoundary Boundary, string Sha, ProviderEntityLink? Link)>();
        foreach (ProviderFieldBoundary boundary in value.Boundaries.DistinctBy(x => x.ExternalBoundaryId, StringComparer.Ordinal))
        {
            string sha = Hash(boundary with { ModifiedAt = null });
            ProviderEntityLink? link = await FindLinkAsync(source.ConnectionId, BoundaryResource, boundary.ExternalBoundaryId, ct);
            if (link?.Matches(sha) == true) { link.Touch(now); continue; }
            changed.Add((boundary, sha, link));
        }
        if (changed.Count == 0) return ProviderRecordOutcome.Done;

        var collection = new JsonObject
        {
            ["type"] = "FeatureCollection",
            ["features"] = new JsonArray(changed.Select(item => (JsonNode)new JsonObject
            {
                ["type"] = "Feature",
                ["geometry"] = JsonNode.Parse(item.Boundary.GeoJsonGeometry),
                ["properties"] = new JsonObject
                {
                    ["name"] = item.Boundary.FieldName,
                    ["externalReference"] = item.Boundary.ExternalFieldId,
                    ["provider"] = source.ProviderCode,
                    ["providerBoundaryId"] = item.Boundary.ExternalBoundaryId,
                    ["boundaryName"] = item.Boundary.BoundaryName,
                    ["providerAreaHa"] = item.Boundary.AreaHectares,
                    ["modifiedAt"] = item.Boundary.ModifiedAt?.ToString("O")
                }
            }).ToArray())
        };
        byte[] bytes = Encoding.UTF8.GetBytes(collection.ToJsonString());
        string fileSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        GeospatialImportJob? job = await db.GeospatialImportJobs.FirstOrDefaultAsync(x => x.FarmId == source.FarmId && x.Sha256 == fileSha
            && x.Format == GeospatialImportFormat.GeoJson, ct);
        if (job is null)
        {
            Guid jobId = Guid.NewGuid();
            await using (var content = new MemoryStream(bytes, writable: false))
            {
                string objectKey = await storage.PutImportAsync(tenant.TenantId, jobId, "application/geo+json", content, bytes.Length, ct);
                job = new GeospatialImportJob(jobId, source.FarmId, GeospatialImportFormat.GeoJson,
                    $"{source.ProviderCode}-boundaries-{now:yyyyMMddHHmmss}.geojson", "application/geo+json", bytes.Length, fileSha,
                    objectKey, GeospatialImportParser.Version);
            }
            db.GeospatialImportJobs.Add(job);
            GeospatialParseResult parsed = parser.Parse(GeospatialImportFormat.GeoJson, bytes);
            if (parsed.FileIssues.Count > 0) job.Fail(parsed.FileIssues[0].Code, parsed.FileIssues[0].Message, now);
            else
            {
                job.DescribeSource(parsed.SourceCrs, JsonSerializer.Serialize(parsed.FileWarnings, JsonOptions));
                foreach (ParsedGeospatialFeature feature in parsed.Features)
                    db.GeospatialImportFeatures.Add(new GeospatialImportFeature(Guid.NewGuid(), job.Id, feature.Ordinal, feature.Name,
                        feature.Boundary, feature.PropertiesJson, JsonSerializer.Serialize(feature.Issues, JsonOptions), feature.IsEligible));
                job.CompleteValidation(parsed.Features.Count, parsed.Features.Count(x => x.IsEligible),
                    parsed.FileWarnings.Count + parsed.Features.Sum(x => x.Issues.Count(issue => issue.Severity == "warning")),
                    parsed.Features.Sum(x => x.Issues.Count(issue => issue.Severity == "error")), now);
            }
            AddEvent(source, "BoundaryPreviewStaged", nameof(GeospatialImportJob), job.Id, new
            {
                job.Id, job.FarmId, job.Status, job.FeatureCount, source.ProviderCode, Boundaries = changed.Count
            }, now, "integration.boundaries.staged");
        }
        foreach ((ProviderFieldBoundary boundary, string sha, ProviderEntityLink? link) in changed)
            if (link is null)
                db.ProviderEntityLinks.Add(new ProviderEntityLink(Guid.NewGuid(), source.ConnectionId, BoundaryResource, boundary.ExternalBoundaryId,
                    nameof(GeospatialImportJob), job.Id, sha, now));
            else link.Relink(nameof(GeospatialImportJob), job.Id, sha, now);
        return ProviderRecordOutcome.Done;
    }

    private async Task<ProviderRecordOutcome> OperationAsync(ProviderSyncSource source, ProviderFieldOperationValue value, DateTimeOffset now,
        CancellationToken ct)
    {
        string sha = Hash(value with { Machines = value.Machines.Select(x => x with { SuggestedCode = string.Empty }).ToArray() });
        ProviderEntityLink? link = await FindLinkAsync(source.ConnectionId, OperationResource, value.ExternalOperationId, ct);
        if (link?.Matches(sha) == true) { link.Touch(now); return ProviderRecordOutcome.Done; }
        if (link is not null)
        {
            MachineryTaskFile? previous = await db.MachineryTaskFiles.SingleOrDefaultAsync(x => x.Id == link.LocalEntityId, ct);
            if (previous is not null && await db.MachineryTaskApplications.AnyAsync(x => x.TaskFileId == previous.Id, ct))
                return ProviderRecordOutcome.Rejected("operation_corrected_after_apply",
                    $"The provider corrected operation '{value.ExternalOperationId}' after task file {previous.Id} was applied; correct the recorded operation instead.");
            if (previous is not null && previous.Status is ExchangeStatus.Received or ExchangeStatus.Validated)
                previous.Reject(now, "Superseded by a corrected version from the provider.");
        }

        Guid? equipmentId = null;
        foreach (ProviderEquipmentValue machine in value.Machines)
            equipmentId ??= await EquipmentAsync(source, machine, now, ct);
        if (equipmentId is null)
            return ProviderRecordOutcome.Rejected("operation_machine_missing",
                $"Operation '{value.ExternalOperationId}' names no machine that can be matched or created; it cannot be staged.");

        Guid? fieldId = await db.FarmFields.Where(x => x.FarmId == source.FarmId && x.ExternalReference == value.ExternalFieldId)
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        byte[] archive = IsoXmlCompletedTaskWriter.Write(new IsoXmlCompletedTaskRequest(
            typeof(ProviderMachineryRecorder).Assembly.GetName().Version?.ToString(3) ?? "1.0.0", source.ProviderCode,
            value.OperationType, value.ExternalFieldId, value.FieldName ?? value.ExternalFieldId, fieldId, value.StartedAt, value.EndedAt,
            value.AreaHectares, value.Products.Where(x => !x.IsOutput)
                .Select(x => new IsoXmlCompletedProduct(x.Name, x.TotalQuantity, x.RatePerHectare, x.Unit)).ToArray()));
        string archiveSha = Convert.ToHexStringLower(SHA256.HashData(archive));
        Guid fileId = Guid.NewGuid();
        string objectKey;
        await using (var content = new MemoryStream(archive, writable: false))
            objectKey = await storage.PutImportAsync(tenant.TenantId, fileId, "application/zip", content, archive.Length, ct);
        var file = new MachineryTaskFile(fileId, source.FarmId, equipmentId.Value, null, fieldId, MachineryTaskDirection.Import,
            MachineryTaskFormat.IsoXml, Truncate($"{source.ProviderCode}-{value.OperationType}-{value.StartedAt:yyyyMMdd}-{Safe(value.ExternalOperationId)}.zip", 255),
            objectKey, archive.Length, archiveSha, 4, IsoXmlCompletedTaskWriter.MappingVersion(source.ProviderCode),
            Truncate($"{source.ProviderCode}:{value.ExternalOperationId}:{sha[..12]}", 240), now);
        db.MachineryTaskFiles.Add(file);
        if (link is null)
            db.ProviderEntityLinks.Add(new ProviderEntityLink(Guid.NewGuid(), source.ConnectionId, OperationResource, value.ExternalOperationId,
                nameof(MachineryTaskFile), file.Id, sha, now));
        else link.Relink(nameof(MachineryTaskFile), file.Id, sha, now);
        AddEvent(source, "OperationStagedFromProvider", nameof(MachineryTaskFile), file.Id, new
        {
            file.Id, file.FarmId, file.EquipmentId, file.FieldId, value.OperationType, value.ExternalOperationId, source.ProviderCode,
            Corrected = link is not null, value.Warnings
        }, now, "MachineryTaskFile.Received", file.FarmId);
        return ProviderRecordOutcome.Done;
    }

    private async Task<ProviderEntityLink?> FindLinkAsync(Guid connectionId, string resource, string externalId, CancellationToken ct) =>
        db.ProviderEntityLinks.Local.FirstOrDefault(x => x.ConnectionId == connectionId && x.ResourceType == resource && x.ExternalId == externalId)
        ?? await db.ProviderEntityLinks.FirstOrDefaultAsync(x => x.ConnectionId == connectionId && x.ResourceType == resource
            && x.ExternalId == externalId, ct);

    private async Task<string> UniqueCodeAsync(Guid farmId, string suggested, CancellationToken ct)
    {
        string root = Truncate(string.Concat((suggested ?? string.Empty).ToUpperInvariant().Where(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_')), 54);
        if (root.Length == 0) root = "PROVIDER";
        string[] taken = (await db.EquipmentAssets.Where(x => x.FarmId == farmId && x.Code.StartsWith(root)).Select(x => x.Code).ToListAsync(ct))
            .Concat(db.EquipmentAssets.Local.Where(x => x.FarmId == farmId).Select(x => x.Code)).ToArray();
        string code = root;
        for (int suffix = 2; taken.Contains(code, StringComparer.OrdinalIgnoreCase); suffix++) code = $"{root}-{suffix}";
        return code;
    }

    private void AddEvent(ProviderSyncSource source, string action, string entityType, Guid entityId, object payload, DateTimeOffset now,
        string? eventType = null, Guid? farmId = null)
    {
        string json = JsonSerializer.Serialize(payload, JsonOptions);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, $"provider:{source.ProviderCode}", null, action, entityType,
            entityId, farmId ?? source.FarmId, null, json, Activity.Current?.TraceId.ToString()));
        if (eventType is not null) db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, eventType, json, now));
    }

    private static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions)));

    private static string Safe(string value) => Truncate(string.Concat(value.Where(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_')), 60);

    private static string? Optional(string? value, int maximum) => string.IsNullOrWhiteSpace(value) ? null : Truncate(value.Trim(), maximum);

    private static string Truncate(string value, int maximum) => value.Length <= maximum ? value : value[..maximum];
}
