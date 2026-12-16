using System.Security.Cryptography;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.EquipmentAsset;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;
using EdgIQ.MurimiOS.Domain.WorkOrder;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.ExportTaskData;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using EquipmentStatus = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentStatus;
using MachineryTaskFile = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskFile;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using SyncChange = global::EdgIQ.MurimiOS.Domain.SyncClient.SyncChange;
using WorkOrderStatus = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkOrderStatus;
using WorkResourceStatus = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkResourceStatus;
using WorkResourceType = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkResourceType;

/// <summary>
/// Generates an ISOXML TASKDATA archive for an approved work order (planned, assigned or in progress), stores it
/// through media storage and tracks it as an export task file. Marking it delivered stays a separate transition.
/// </summary>
public sealed class ExportTaskDataHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IMediaStorage storage,
    ITenantContext tenant, IRequestActorContext actor, TimeProvider clock) : IRequestHandler<ExportTaskDataCommand, UseCaseResult>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly WorkOrderStatus[] Approved = [WorkOrderStatus.Planned, WorkOrderStatus.Assigned, WorkOrderStatus.InProgress];

    public async Task<UseCaseResult> Handle(ExportTaskDataCommand message, CancellationToken cancellationToken)
    {
        ExportTaskDataRequest request = message.request;
        var order = await db.WorkOrders.AsNoTracking().SingleOrDefaultAsync(value => value.Id == message.workOrderId, cancellationToken);
        if (order is null || !await scope.CanAccessFarmAsync(order.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        if (!Approved.Contains(order.Status))
            return Conflict("work_order_not_approved", "Only planned, assigned or in-progress work orders can be exported to a machine.");
        if (request is null || !await db.EquipmentAssets.AnyAsync(value => value.Id == request.EquipmentId && value.FarmId == order.FarmId
                && value.Status != EquipmentStatus.Retired, cancellationToken))
            return Bad("equipment_scope_invalid", "The equipment is unavailable for this farm.");
        Guid fileId = request.Id is { } requestedId && requestedId != Guid.Empty ? requestedId : Guid.NewGuid();
        if (await db.MachineryTaskFiles.AnyAsync(value => value.Id == fileId, cancellationToken))
            return Conflict("task_file_exists", "A task file with this id already exists.");

        var farm = await db.Farms.AsNoTracking().Where(value => value.Id == order.FarmId)
            .Select(value => new { value.Id, value.Name }).SingleAsync(cancellationToken);
        MultiPolygon? boundary = null; decimal areaHa = 0; Guid? fieldId = order.FieldId;
        if (order.CropZoneId is { } cropZoneId
            && await db.CropZones.AsNoTracking().Where(value => value.Id == cropZoneId)
                .Select(value => new { value.FieldId, value.Boundary, value.AreaHa }).SingleOrDefaultAsync(cancellationToken) is { } zone)
        { boundary = zone.Boundary; areaHa = zone.AreaHa; fieldId = zone.FieldId; }
        else if (fieldId is { } orderField)
        {
            var version = await db.FieldBoundaryVersions.AsNoTracking()
                .Where(value => value.FieldId == orderField && (order.BoundaryVersionId == null ? value.ValidTo == null : value.Id == order.BoundaryVersionId))
                .Select(value => new { value.Boundary, value.AreaHa }).FirstOrDefaultAsync(cancellationToken);
            if (version is not null) { boundary = version.Boundary; areaHa = version.AreaHa; }
        }
        if (fieldId is null || boundary is null || areaHa <= 0)
            return Bad("work_order_field_required", "The work order needs a field or crop zone with a boundary to export a machine task.");
        string fieldName = await db.FarmFields.AsNoTracking().Where(value => value.Id == fieldId).Select(value => value.Name).SingleAsync(cancellationToken);

        var resources = await (from resource in db.WorkOrderResources.AsNoTracking()
                               join input in db.AgriculturalInputs.AsNoTracking() on resource.AgriculturalInputId equals input.Id
                               where resource.WorkOrderId == order.Id && resource.ResourceType == WorkResourceType.Input
                                   && resource.Status != WorkResourceStatus.Released
                               select new { InputId = input.Id, input.Name, resource.Quantity, resource.Unit }).ToListAsync(cancellationToken);
        var products = resources.GroupBy(value => new { value.InputId, value.Name, value.Unit })
            .Select(group => new IsoXmlExportProduct(group.Key.InputId, group.Key.Name,
                Math.Round(group.Sum(value => value.Quantity) / areaHa, 6), group.Key.Unit is "head" ? "each" : group.Key.Unit))
            .ToArray();

        byte[] archive;
        try
        {
            archive = IsoXmlTaskDataWriter.Write(new IsoXmlExportRequest(
                typeof(ExportTaskDataHandler).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
                farm.Id, farm.Name, fieldId.Value, fieldName, boundary, areaHa, order.Id, order.Number, order.Title, products));
        }
        catch (ArgumentException exception) { return Bad("task_data_export_invalid", exception.Message); }

        string sha256 = Convert.ToHexStringLower(SHA256.HashData(archive));
        await using var content = new MemoryStream(archive, writable: false);
        string objectKey = await storage.PutExportAsync(tenant.TenantId, fileId, "isoxml-taskdata", "zip", "application/zip",
            content, archive.Length, cancellationToken);
        DateTimeOffset now = clock.GetUtcNow();
        string fileName = $"TASKDATA-{Safe(order.Number)}.zip";
        var file = new MachineryTaskFile(fileId, order.FarmId, request.EquipmentId, order.Id, fieldId, MachineryTaskDirection.Export,
            MachineryTaskFormat.IsoXml, fileName, objectKey, archive.Length, sha256, IsoXmlTaskDataWriter.SchemaVersion,
            IsoXmlTaskDataWriter.MappingVersion, null, now);
        // The platform generated and checked the archive, so it is validated; delivery stays a manual or adapter step.
        file.Validate();
        db.MachineryTaskFiles.Add(file);
        string json = JsonSerializer.Serialize(new
        {
            file.Id, file.FarmId, file.EquipmentId, file.WorkOrderId, file.FieldId, file.Direction, file.Format,
            file.FileName, file.ByteSize, file.Sha256, file.SchemaVersion, file.MappingVersion, file.Status,
            Products = products.Length
        }, JsonOptions);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId, "TaskDataExported",
            typeof(MachineryTaskFile).FullName!, file.Id, file.FarmId, actor.ScopeOrganisationNodeId, json,
            System.Diagnostics.Activity.Current?.TraceId.ToString()));
        db.SyncChanges.Add(new SyncChange(tenant.TenantId, file.FarmId, nameof(MachineryTaskFile), file.Id, "Exported", json, now));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "MachineryTaskFile.Exported", json, now));
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.Created($"/api/v1/connected/task-files/{file.Id}/isoxml-export", file);
    }

    private static string Safe(string value)
    {
        string text = string.Concat(value.Where(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'));
        return text.Length == 0 ? "work-order" : text.Length > 60 ? text[..60] : text;
    }

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
