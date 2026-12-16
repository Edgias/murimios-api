using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.MachineryTaskFile;

/// <summary>
/// Append-only record that one task inside an imported task file was turned into operation records.
/// The (task file, external task id) pair is unique, which makes applying a task file idempotent.
/// </summary>
public sealed class MachineryTaskApplication : TenantEntity
{
    private MachineryTaskApplication() { }

    public MachineryTaskApplication(Guid id, Guid taskFileId, string externalTaskId, Guid fieldId,
        IReadOnlyCollection<Guid> operationIds, IReadOnlyCollection<Guid> inventoryMovementIds,
        DateTimeOffset appliedAt, string appliedBy) : base(id)
    {
        if (taskFileId == Guid.Empty || fieldId == Guid.Empty)
            throw new ArgumentException("A task file and field are required.");
        if (operationIds is null || operationIds.Count == 0 || operationIds.Any(value => value == Guid.Empty))
            throw new ArgumentException("At least one operation record is required.", nameof(operationIds));
        if (inventoryMovementIds is null || inventoryMovementIds.Any(value => value == Guid.Empty))
            throw new ArgumentException("Inventory movement ids must be non-empty.", nameof(inventoryMovementIds));
        string task = externalTaskId?.Trim() ?? string.Empty;
        if (task.Length is 0 or > 64) throw new ArgumentException("An external task id of up to 64 characters is required.", nameof(externalTaskId));
        string actor = appliedBy?.Trim() ?? string.Empty;
        if (actor.Length is 0 or > 200) throw new ArgumentException("The applying actor is required.", nameof(appliedBy));
        TaskFileId = taskFileId;
        ExternalTaskId = task;
        FieldId = fieldId;
        OperationIds = operationIds.ToArray();
        InventoryMovementIds = inventoryMovementIds.ToArray();
        AppliedAt = appliedAt.ToUniversalTime();
        AppliedBy = actor;
    }

    public Guid TaskFileId { get; private set; }
    public string ExternalTaskId { get; private set; } = string.Empty;
    public Guid FieldId { get; private set; }
    public Guid[] OperationIds { get; private set; } = [];
    public Guid[] InventoryMovementIds { get; private set; } = [];
    public DateTimeOffset AppliedAt { get; private set; }
    public string AppliedBy { get; private set; } = string.Empty;
}
