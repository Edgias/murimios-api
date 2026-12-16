using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationPlan;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class CreateRotationPlanHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IRequestActorContext actor,
    ITenantContext tenant, TimeProvider clock, UseCaseContext context) : IRequestHandler<CreateRotationPlanCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(CreateRotationPlanCommand message, CancellationToken cancellationToken)
    {
        if (!await scope.CanAccessFarmAsync(message.FarmId, cancellationToken)
            || !await db.Farms.AnyAsync(x => x.Id == message.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        Guid id = message.Request.Id is { } requested && requested != Guid.Empty ? requested : Guid.NewGuid();
        DateTimeOffset now = clock.GetUtcNow();
        RotationPlan plan;
        try { plan = new RotationPlan(id, id, message.FarmId, message.Request.Name, 1, null, now, actor.Subject); }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "rotation_plan_invalid", message = ex.Message }); }
        (RotationPlanEntry[] entries, string? error) = await RotationPlanning.CreateEntriesAsync(db, message.FarmId, id,
            message.Request.Entries, cancellationToken);
        if (error is not null) return UseCaseResults.BadRequest(new { code = "rotation_plan_invalid", message = error });
        db.RotationPlans.Add(plan);
        db.RotationPlanEntries.AddRange(entries);
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationPlan), plan.Id, plan.FarmId,
            "Created", new { plan.Id, plan.Name, plan.Revision, plan.Status, Entries = entries.Length }, now);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return UseCaseResults.Conflict(new { code = "rotation_plan_conflict", message = "A rotation plan with this id already exists." }); }
        return UseCaseResults.Created($"/api/v1/crop-planning/rotation-plans/{plan.Id}",
            await RotationPlanning.BuildDetailAsync(db, plan, cancellationToken));
    }
}
