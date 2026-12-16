using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using EdgIQ.MurimiOS.Application.Common.Operations;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.ApplyTaskData;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using ExchangeStatus = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.ExchangeStatus;
using MachineryTaskApplication = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskApplication;
using MachineryTaskFile = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskFile;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
using WorkOrderResult = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkOrderResult;
using WorkResultType = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkResultType;

/// <summary>
/// Turns reviewed ISOXML tasks into operation records through the shared operation-recording path.
/// Each task is applied at most once per task file; blocked tasks are left for a later apply.
/// </summary>
public sealed class ApplyTaskDataHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IsoXmlTaskDataPlanner planner,
    FieldOperationRecorder recorder, ITenantContext tenant, IRequestActorContext actor, TimeProvider clock)
    : IRequestHandler<ApplyTaskDataCommand, UseCaseResult>
{
    public const string AppliedOutcome = "applied";
    public const string AlreadyAppliedOutcome = "already_applied";
    public const string BlockedOutcome = "blocked";
    public const string FailedOutcome = "failed";
    public const string SkippedOutcome = "skipped";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<UseCaseResult> Handle(ApplyTaskDataCommand message, CancellationToken cancellationToken)
    {
        ApplyTaskDataRequest request = message.request ?? new ApplyTaskDataRequest(null, null);
        MachineryTaskFile? file = await db.MachineryTaskFiles.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == message.taskFileId, cancellationToken);
        if (file is null || !await scope.CanAccessFarmAsync(file.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        if (file.Format != MachineryTaskFormat.IsoXml || file.Direction != MachineryTaskDirection.Import)
            return Conflict("task_file_not_interpreted", $"{file.Direction} {file.Format} task files are tracked as metadata only and cannot be applied.");
        if (file.Status == ExchangeStatus.Rejected)
            return Conflict("task_file_rejected", "A rejected task file cannot be applied.");
        if (!actor.HasPermission(PlatformPermissions.ProductionWrite))
            return UseCaseResults.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Serialise applies of the same file so concurrent calls cannot both record a task.
        string lockKey = $"machinery-task-file:{file.Id:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", cancellationToken);

        TaskDataPlan plan = await planner.PlanAsync(file, request.Overrides, cancellationToken);
        if (plan.Preview is not { } preview)
            return UseCaseResults.UnprocessableEntity(new { code = plan.FailureCode, message = plan.FailureMessage });
        HashSet<string>? requested = request.TaskIds is { Count: > 0 } ids ? ids.ToHashSet(StringComparer.Ordinal) : null;
        if (requested is not null && requested.FirstOrDefault(id => preview.Tasks.All(task => task.TaskId != id)) is { } unknown)
            return Bad("task_unknown", $"The task file has no task '{unknown}'.");
        bool issuesStock = preview.Tasks.Any(task => task.Status == TaskDataTaskStatus.Ready
            && (requested is null || requested.Contains(task.TaskId))
            && task.Products.Any(product => product.InventoryEffect == TaskDataInventoryEffect.Issue));
        if (issuesStock && !actor.HasPermission(PlatformPermissions.InventoryWrite))
            return UseCaseResults.Forbid();

        var results = new List<TaskDataApplyResult>();
        foreach (TaskDataPreviewTask task in preview.Tasks)
        {
            if (requested is not null && !requested.Contains(task.TaskId))
            {
                results.Add(Result(task.TaskId, SkippedOutcome, [], [], []));
                continue;
            }
            if (task.Status == TaskDataTaskStatus.Applied)
            {
                results.Add(Result(task.TaskId, AlreadyAppliedOutcome, task.AppliedOperationIds, task.AppliedInventoryMovementIds, []));
                continue;
            }
            if (task.Status == TaskDataTaskStatus.Blocked)
            {
                results.Add(Result(task.TaskId, BlockedOutcome, [], [], task.Unmatched));
                continue;
            }

            const string savepoint = "machinery_task";
            await transaction.CreateSavepointAsync(savepoint, cancellationToken);
            try
            {
                (Guid[] operations, Guid[] movements) = await RecordAsync(file, task, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
                results.Add(Result(task.TaskId, AppliedOutcome, operations, movements, []));
            }
            catch (Exception exception) when (exception is OperationRejectedException or ArgumentException
                or InvalidOperationException or DbUpdateException)
            {
                await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
                db.ChangeTracker.Clear();
                string code = exception is OperationRejectedException rejected ? rejected.Code
                    : exception is DbUpdateException ? "task_apply_conflict" : "validation_failed";
                results.Add(Result(task.TaskId, FailedOutcome, [], [], [new TaskDataIssue(code, exception.Message)]));
            }
        }

        DateTimeOffset now = clock.GetUtcNow();
        MachineryTaskFile tracked = await db.MachineryTaskFiles.SingleAsync(value => value.Id == file.Id, cancellationToken);
        if (tracked.Status == ExchangeStatus.Received) tracked.Validate();
        int appliedNow = results.Count(result => result.Outcome == AppliedOutcome);
        int total = preview.Tasks.Count;
        int done = await db.MachineryTaskApplications.CountAsync(value => value.TaskFileId == file.Id, cancellationToken);
        if (tracked.Status == ExchangeStatus.Validated && total > 0 && done == total) tracked.Complete(now);
        if (appliedNow > 0 || db.ChangeTracker.HasChanges())
        {
            db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
                "TaskDataApplied", typeof(MachineryTaskFile).FullName!, file.Id, file.FarmId, actor.ScopeOrganisationNodeId,
                JsonSerializer.Serialize(new { file.Id, file.Sha256, AppliedTasks = appliedNow, AppliedTotal = done, Tasks = total, tracked.Status }, JsonOptions),
                System.Diagnostics.Activity.Current?.TraceId.ToString()));
            if (appliedNow > 0)
                db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "MachineryTaskFile.Applied",
                    JsonSerializer.Serialize(new { TaskFileId = file.Id, file.FarmId, AppliedTasks = appliedNow, tracked.Status }, JsonOptions), now));
            await db.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return UseCaseResults.Ok(new TaskDataApplyResponse(file.Id, tracked.Status, results));
    }

    private async Task<(Guid[] Operations, Guid[] Movements)> RecordAsync(MachineryTaskFile file, TaskDataPreviewTask task,
        CancellationToken cancellationToken)
    {
        TaskDataFieldMatch field = task.Field ?? throw new InvalidOperationException("A ready task has a field.");
        DateTimeOffset occurredAt = task.StartedAt ?? throw new InvalidOperationException("A ready task has a start time.");
        DateTimeOffset now = clock.GetUtcNow();
        string notes = Truncate($"ISOXML task {task.TaskId} '{task.Designator}' from {file.FileName}", 2_000);
        var operations = new List<Guid>();
        var movements = new List<Guid>();
        int index = 0;
        foreach (TaskDataPreviewProduct product in task.Products.Where(value => value.InventoryEffect == TaskDataInventoryEffect.Issue))
        {
            RecordedOperation recorded = await recorder.ApplyInputToCropZoneAsync(new InputApplicationInput(
                task.CropZoneId!.Value, product.StockLotId!.Value, product.DisplayQuantity!.Value, occurredAt,
                Truncate($"{notes}; product {product.Designator}", 2_000)), SourceId(file.Id, task.TaskId, ++index), now, cancellationToken);
            operations.Add(recorded.OperationId);
            if (recorded.InventoryMovementId is { } movement) movements.Add(movement);
        }
        if (operations.Count == 0)
        {
            RecordedOperation recorded = task.CropZoneId is { } cropZoneId
                ? await recorder.RecordCropZoneOperationAsync(new CropZoneOperationInput(cropZoneId, task.OperationType, occurredAt, notes),
                    SourceId(file.Id, task.TaskId, 0), now, cancellationToken)
                : await recorder.RecordFieldOperationAsync(new FieldOperationInput(field.FieldId,
                    field.BoundaryVersionId ?? throw new InvalidOperationException("A ready task has a boundary version."),
                    task.OperationType, occurredAt, notes), SourceId(file.Id, task.TaskId, 0), now, cancellationToken);
            operations.Add(recorded.OperationId);
        }
        if (task.WorkOrderId is { } workOrderId && IsoXmlTaskDataPlanner.CanAttachResults(await db.WorkOrders
                .Where(value => value.Id == workOrderId).Select(value => value.Status).SingleAsync(cancellationToken)))
            foreach (Guid operation in operations)
                db.WorkOrderResults.Add(new WorkOrderResult(Guid.NewGuid(), workOrderId, WorkResultType.FieldOperation, operation,
                    Truncate($"Recorded from ISOXML task {task.TaskId}.", 2_000), now, actor.Subject));
        db.MachineryTaskApplications.Add(new MachineryTaskApplication(Guid.NewGuid(), file.Id, task.TaskId, field.FieldId,
            operations, movements, now, actor.Subject));
        return (operations.ToArray(), movements.ToArray());
    }

    /// <summary>A stable source command id per task file, task and product, so recorded operations trace back to the file.</summary>
    internal static Guid SourceId(Guid taskFileId, string taskId, int index)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"isoxml:{taskFileId:N}:{taskId}:{index}"));
        byte[] bytes = hash[..16];
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    private static TaskDataApplyResult Result(string taskId, string outcome, IReadOnlyList<Guid> operations,
        IReadOnlyList<Guid> movements, IReadOnlyList<TaskDataIssue> issues) => new(taskId, outcome, operations, movements, issues);

    private static string Truncate(string value, int maximum) => value.Length <= maximum ? value : value[..maximum];

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
