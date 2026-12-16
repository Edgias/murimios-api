using EdgIQ.MurimiOS.Domain.MachineryTaskFile;

namespace EdgIQ.MurimiOS.Application.Common.Machinery;

public static class TaskDataTaskStatus
{
    public const string Ready = "ready";
    public const string Blocked = "blocked";
    public const string Applied = "applied";
}

public static class TaskDataInventoryEffect
{
    /// <summary>The applied quantity is issued from a stock lot through the input-application path.</summary>
    public const string Issue = "issue";
    /// <summary>The linked work order already reserves this input; completing the work order consumes it.</summary>
    public const string ReservedByWorkOrder = "reserved_by_work_order";
    /// <summary>No quantity was reported, so no stock moves.</summary>
    public const string None = "none";
}

public sealed record TaskDataPreviewResponse(
    Guid TaskFileId,
    Guid FarmId,
    MachineryTaskFormat Format,
    MachineryTaskDirection Direction,
    ExchangeStatus Status,
    bool Interpreted,
    string? NotInterpretedReason,
    string ReaderVersion,
    int? VersionMajor,
    int? VersionMinor,
    string? ManagementSoftware,
    string? TaskController,
    IReadOnlyList<string> SkippedBinaryFiles,
    IReadOnlyList<TaskDataPreviewTask> Tasks);

public sealed record TaskDataPreviewTask(
    string TaskId,
    string Designator,
    int? TaskStatus,
    string Status,
    TaskDataFieldMatch? Field,
    Guid? WorkOrderId,
    Guid? CropZoneId,
    string OperationType,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    decimal? AreaHa,
    IReadOnlyList<TaskDataPreviewProduct> Products,
    IReadOnlyList<TaskDataIssue> Unmatched,
    IReadOnlyList<TaskDataIssue> Warnings,
    IReadOnlyList<string> SkippedTimeLogs,
    IReadOnlyList<Guid> AppliedOperationIds,
    IReadOnlyList<Guid> AppliedInventoryMovementIds);

public sealed record TaskDataFieldMatch(
    Guid FieldId,
    string FieldName,
    Guid? BoundaryVersionId,
    string MatchedBy,
    double? OverlapRatio,
    string? PartfieldId,
    string? PartfieldDesignator);

public sealed record TaskDataPreviewProduct(
    string ProductId,
    string Designator,
    Guid? InputId,
    string? InputName,
    decimal? Quantity,
    string? Unit,
    decimal? DisplayQuantity,
    string? DisplayUnit,
    decimal? PlannedRatePerHa,
    string? PlannedRateUnit,
    Guid? StockLotId,
    string InventoryEffect);

public sealed record TaskDataIssue(string Code, string Message);

public sealed record TaskDataApplyResponse(
    Guid TaskFileId,
    ExchangeStatus Status,
    IReadOnlyList<TaskDataApplyResult> Results);

/// <summary>Outcome per task: applied (now), already_applied, blocked, failed or skipped (not requested).</summary>
public sealed record TaskDataApplyResult(
    string TaskId,
    string Outcome,
    IReadOnlyList<Guid> OperationIds,
    IReadOnlyList<Guid> InventoryMovementIds,
    IReadOnlyList<TaskDataIssue> Issues);

/// <summary>Reviewer choices that replace the automatic match for one task.</summary>
public sealed record TaskDataOverride(
    string TaskId,
    Guid? FieldId,
    Guid? CropZoneId,
    IReadOnlyList<TaskDataProductOverride>? Products);

public sealed record TaskDataProductOverride(string ProductId, Guid? InputId, Guid? StockLotId);
