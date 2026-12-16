using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ReplaceRotationDraft;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class ReplaceRotationDraftHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IRequestActorContext actor,
    ITenantContext tenant, TimeProvider clock, UseCaseContext context) : IRequestHandler<ReplaceRotationDraftCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ReplaceRotationDraftCommand message, CancellationToken cancellationToken)
    {
        RotationPlan? plan = await db.RotationPlans.SingleOrDefaultAsync(x => x.Id == message.PlanId, cancellationToken);
        if (plan is null || !await scope.CanAccessFarmAsync(plan.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        if (plan.Status != RotationPlanStatus.Draft)
            return UseCaseResults.Conflict(new { code = "rotation_plan_not_draft", message = "Only a draft rotation plan can be edited; create a revision instead." });
        try { if (message.Request.Name is not null) plan.Rename(message.Request.Name); }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "rotation_plan_invalid", message = ex.Message }); }
        (RotationPlanEntry[] entries, string? error) = await RotationPlanning.CreateEntriesAsync(db, plan.FarmId, plan.Id,
            message.Request.Entries, cancellationToken);
        if (error is not null) return UseCaseResults.BadRequest(new { code = "rotation_plan_invalid", message = error });
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.RotationPlanEntries.RemoveRange(await db.RotationPlanEntries.Where(x => x.PlanId == plan.Id).ToArrayAsync(cancellationToken));
        // Remove first so the (plan, field, season) unique index never sees the old and new rows together.
        await db.SaveChangesAsync(cancellationToken);
        db.RotationPlanEntries.AddRange(entries);
        DateTimeOffset now = clock.GetUtcNow();
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationPlan), plan.Id, plan.FarmId,
            "DraftReplaced", new { plan.Id, plan.Name, plan.Revision, Entries = entries.Length }, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return UseCaseResults.Ok(await RotationPlanning.BuildDetailAsync(db, plan, cancellationToken));
    }
}
