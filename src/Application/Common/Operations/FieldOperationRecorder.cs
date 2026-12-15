using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Domain.FieldOperationRecord;
using EdgIQ.MurimiOS.Domain.InventoryMovement;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using EdgIQ.MurimiOS.Domain.SyncClient;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Operations;
using FieldOperationRecord = global::EdgIQ.MurimiOS.Domain.FieldOperationRecord.FieldOperationRecord;
using InventoryMovement = global::EdgIQ.MurimiOS.Domain.InventoryMovement.InventoryMovement;
using InventoryMovementType = global::EdgIQ.MurimiOS.Domain.InventoryMovement.InventoryMovementType;
using MeasuredQuantity = global::EdgIQ.MurimiOS.Domain.Common.MeasuredQuantity;
using MeasurementUnits = global::EdgIQ.MurimiOS.Domain.Common.MeasurementUnits;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using SyncChange = global::EdgIQ.MurimiOS.Domain.SyncClient.SyncChange;

/// <summary>
/// The single operation-recording path for field, crop-zone and input-application operations.
/// Offline sync commands and applied machinery task files both record through it, so the sync
/// change feed, outbox and inventory effects are identical. Callers own the transaction and SaveChanges;
/// the source command id is the caller's idempotency key.
/// </summary>
public sealed class FieldOperationRecorder(
    IPlatformDbContext dbContext,
    IOrganisationScopeAccess scopeAccess,
    ITenantContext tenantContext)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<RecordedOperation> RecordFieldOperationAsync(
        FieldOperationInput payload,
        Guid sourceCommandId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        var field = await dbContext.FarmFields
            .Where(x => x.Id == payload.FieldId)
            .Select(x => new { x.Id, x.FarmId })
            .SingleOrDefaultAsync(cancellationToken);
        bool boundaryExists = await dbContext.FieldBoundaryVersions
            .AnyAsync(x => x.Id == payload.BoundaryVersionId && x.FieldId == payload.FieldId, cancellationToken);

        if (field is null || !boundaryExists
            || !await scopeAccess.CanAccessFarmAsync(field.FarmId, cancellationToken))
        {
            throw new OperationRejectedException("field_not_found", "The field or its boundary version is unavailable in this tenant.");
        }

        Guid resultId = Guid.NewGuid();
        var record = new FieldOperationRecord(
            resultId,
            payload.FieldId,
            payload.BoundaryVersionId,
            payload.OperationType,
            payload.OccurredAt,
            processedAt,
            sourceCommandId,
            payload.Notes);

        dbContext.FieldOperations.Add(record);
        AddChangeAndOutbox(
            field.FarmId,
            "FieldOperation",
            resultId,
            new
            {
                record.Id,
                record.FieldId,
                record.BoundaryVersionId,
                record.CropZoneId,
                record.OperationType,
                record.OccurredAt,
                record.RecordedAt,
                record.Notes
            },
            processedAt);

        return new RecordedOperation(resultId, null);
    }

    public async Task<RecordedOperation> ApplyInputToCropZoneAsync(
        InputApplicationInput payload,
        Guid sourceCommandId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        var production = await (
            from zone in dbContext.CropZones
            join season in dbContext.GrowingSeasons on zone.SeasonId equals season.Id
            where zone.Id == payload.CropZoneId
            select new { Zone = zone, season.FarmId })
            .SingleOrDefaultAsync(cancellationToken);
        var stock = await (
            from lot in dbContext.InputStockLots
            join input in dbContext.AgriculturalInputs on lot.InputId equals input.Id
            where lot.Id == payload.StockLotId
            select new { Lot = lot, input.FarmId, input.Name, input.Unit, input.DisplayUnit })
            .SingleOrDefaultAsync(cancellationToken);

        if (production is null || stock is null || production.FarmId != stock.FarmId)
        {
            throw new OperationRejectedException(
                "input_context_invalid",
                "The crop zone and stock lot must belong to the same tenant and farm.");
        }
        if (!await scopeAccess.CanAccessFarmAsync(production.FarmId, cancellationToken))
            throw new OperationRejectedException("production_context_invalid", "The crop zone is unavailable in this organisation scope.");

        if (payload.Quantity <= 0)
        {
            throw new OperationRejectedException("invalid_quantity", "Applied quantity must be positive.");
        }

        MeasuredQuantity appliedQuantity;
        try
        {
            appliedQuantity = MeasurementUnits.Capture(payload.Quantity, stock.DisplayUnit, stock.DisplayUnit);
        }
        catch (ArgumentException exception)
        {
            throw new OperationRejectedException("invalid_quantity_unit", exception.Message);
        }

        if (appliedQuantity.CanonicalValue > stock.Lot.QuantityOnHand)
        {
            throw new OperationRejectedException("insufficient_stock", "The issue quantity exceeds stock on hand.");
        }

        DateOnly operationDate = DateOnly.FromDateTime(payload.OccurredAt.UtcDateTime);
        if (stock.Lot.ExpiresOn is { } expiresOn && operationDate > expiresOn)
        {
            throw new OperationRejectedException("stock_expired", "Expired stock cannot be applied to a crop zone.");
        }

        Guid operationId = Guid.NewGuid();
        var operation = new FieldOperationRecord(
            operationId,
            production.Zone.FieldId,
            production.Zone.BoundaryVersionId,
            "InputApplication",
            payload.OccurredAt,
            processedAt,
            sourceCommandId,
            payload.Notes,
            production.Zone.Id);
        var movement = new InventoryMovement(
            Guid.NewGuid(),
            stock.Lot.Id,
            InventoryMovementType.Issue,
            payload.Quantity,
            stock.DisplayUnit,
            payload.OccurredAt,
            operationId,
            sourceCommandId,
            payload.Notes);
        stock.Lot.Issue(movement.Quantity);

        dbContext.FieldOperations.Add(operation);
        dbContext.InventoryMovements.Add(movement);
        AddChangeAndOutbox(
            production.FarmId,
            "InputApplication",
            operationId,
            new
            {
                OperationId = operationId,
                MovementId = movement.Id,
                CropZoneId = production.Zone.Id,
                StockLotId = stock.Lot.Id,
                Input = stock.Name,
                Quantity = movement.Quantity,
                movement.Unit,
                movement.EnteredQuantity,
                movement.EnteredUnit,
                movement.DisplayUnit,
                QuantityOnHand = stock.Lot.QuantityOnHand,
                payload.OccurredAt,
                payload.Notes
            },
            processedAt);

        return new RecordedOperation(operationId, movement.Id);
    }

    public async Task<RecordedOperation> RecordCropZoneOperationAsync(
        CropZoneOperationInput payload,
        Guid sourceCommandId,
        DateTimeOffset processedAt,
        CancellationToken cancellationToken)
    {
        var productionContext = await (
            from zone in dbContext.CropZones
            join season in dbContext.GrowingSeasons on zone.SeasonId equals season.Id
            where zone.Id == payload.CropZoneId
            select new { Zone = zone, season.FarmId }).SingleOrDefaultAsync(cancellationToken);
        if (productionContext is null
            || !await scopeAccess.CanAccessFarmAsync(productionContext.FarmId, cancellationToken))
        {
            throw new OperationRejectedException("crop_zone_not_found", "The crop zone is unavailable in this tenant.");
        }

        Guid resultId = Guid.NewGuid();
        var record = new FieldOperationRecord(
            resultId,
            productionContext.Zone.FieldId,
            productionContext.Zone.BoundaryVersionId,
            payload.OperationType,
            payload.OccurredAt,
            processedAt,
            sourceCommandId,
            payload.Notes,
            productionContext.Zone.Id);

        dbContext.FieldOperations.Add(record);
        AddChangeAndOutbox(
            productionContext.FarmId,
            "CropZoneOperation",
            resultId,
            new
            {
                record.Id,
                record.CropZoneId,
                record.FieldId,
                record.BoundaryVersionId,
                record.OperationType,
                record.OccurredAt,
                record.RecordedAt,
                record.Notes
            },
            processedAt);

        return new RecordedOperation(resultId, null);
    }

    private void AddChangeAndOutbox(Guid farmId, string entityType, Guid entityId, object payload,
        DateTimeOffset changedAt, string? eventType = null)
    {
        string json = JsonSerializer.Serialize(payload, JsonOptions);
        dbContext.SyncChanges.Add(new SyncChange(
            tenantContext.TenantId,
            farmId,
            entityType,
            entityId,
            "Upsert",
            json,
            changedAt));
        dbContext.OutboxMessages.Add(new OutboxMessage(
            Guid.NewGuid(),
            tenantContext.TenantId,
            eventType ?? $"{entityType}.Recorded",
            json,
            changedAt));
    }
}
