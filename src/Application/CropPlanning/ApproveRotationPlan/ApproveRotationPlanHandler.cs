using System.Data;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ApproveRotationPlan;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class ApproveRotationPlanHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IRequestActorContext actor,
    ITenantContext tenant, TimeProvider clock, UseCaseContext context) : IRequestHandler<ApproveRotationPlanCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ApproveRotationPlanCommand message, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        RotationPlan? plan = await db.RotationPlans.SingleOrDefaultAsync(x => x.Id == message.PlanId, cancellationToken);
        if (plan is null || !await scope.CanAccessFarmAsync(plan.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        if (plan.Status != RotationPlanStatus.Draft)
            return UseCaseResults.Conflict(new { code = "invalid_plan_transition", message = "Only a draft rotation plan can be approved." });
        RotationPlanEntry[] entries = await db.RotationPlanEntries.AsNoTracking().Where(x => x.PlanId == plan.Id).ToArrayAsync(cancellationToken);
        try { RotationPlan.ValidateEntries(entries); }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "rotation_plan_incomplete", message = ex.Message }); }
        DateTimeOffset now = clock.GetUtcNow();
        RotationEvaluationResponse evaluation = await RotationPlanning.EvaluateAsync(db, plan.FarmId,
            RotationPlanning.Planned(entries), null, DateOnly.FromDateTime(now.UtcDateTime), cancellationToken);
        if (evaluation.HasBlockingViolations)
        {
            return UseCaseResults.Conflict(new
            {
                code = "rotation_rules_blocking",
                message = "The rotation plan breaks blocking rotation rules and cannot be approved.",
                evaluation
            });
        }

        RotationPlan[] approved = await db.RotationPlans.Where(x => x.Id != plan.Id && x.PlanningGroupId == plan.PlanningGroupId
            && x.Status == RotationPlanStatus.Approved).ToArrayAsync(cancellationToken);
        foreach (RotationPlan earlier in approved) earlier.Supersede(plan.Id, now);
        plan.Approve(now, actor.Subject);
        var payload = new { plan.Id, plan.PlanningGroupId, plan.FarmId, plan.Revision, plan.Status,
            Warnings = evaluation.WarningCount, Superseded = approved.Select(x => x.Id).ToArray() };
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationPlan), plan.Id, plan.FarmId,
            "PlanApproved", payload, now);
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "RotationPlan.Approved", JsonSerializer.Serialize(payload), now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return UseCaseResults.Ok(new RotationPlanApprovalResponse(RotationPlanning.ToSummary(plan, entries), evaluation));
    }
}
