namespace EdgIQ.MurimiOS.Application.Common.Operations;

public sealed record FieldOperationInput(Guid FieldId, Guid BoundaryVersionId, string OperationType,
    DateTimeOffset OccurredAt, string? Notes);

public sealed record CropZoneOperationInput(Guid CropZoneId, string OperationType, DateTimeOffset OccurredAt,
    string? Notes);

/// <summary>Quantity is expressed in the agricultural input's display unit.</summary>
public sealed record InputApplicationInput(Guid CropZoneId, Guid StockLotId, decimal Quantity,
    DateTimeOffset OccurredAt, string? Notes);

public sealed record RecordedOperation(Guid OperationId, Guid? InventoryMovementId);

public sealed class OperationRejectedException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
