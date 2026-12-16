using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRevision;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class CreateRotationRevisionHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IRequestActorContext actor,
    ITenantContext tenant, TimeProvider clock, UseCaseContext context) : IRequestHandler<CreateRotationRevisionCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(CreateRotationRevisionCommand message, CancellationToken cancellationToken)
    {
        RotationPlan? source = await db.RotationPlans.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.PlanId, cancellationToken);
        if (source is null || !await scope.CanAccessFarmAsync(source.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        if (await db.RotationPlans.AnyAsync(x => x.PlanningGroupId == source.PlanningGroupId && x.Status == RotationPlanStatus.Draft, cancellationToken))
            return UseCaseResults.Conflict(new { code = "revision_not_allowed", message = "This rotation plan already has a draft revision; edit or approve it first." });
        int revision = await db.RotationPlans.Where(x => x.PlanningGroupId == source.PlanningGroupId)
            .MaxAsync(x => x.Revision, cancellationToken) + 1;
        Guid id = message.Request.Id is { } requested && requested != Guid.Empty ? requested : Guid.NewGuid();
        DateTimeOffset now = clock.GetUtcNow();
        RotationPlan replacement;
        try
        {
            replacement = new RotationPlan(id, source.PlanningGroupId, source.FarmId, message.Request.Name ?? source.Name,
                revision, source.Id, now, actor.Subject);
        }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "revision_invalid", message = ex.Message }); }
        RotationPlanEntry[] entries = (await db.RotationPlanEntries.AsNoTracking().Where(x => x.PlanId == source.Id)
                .ToArrayAsync(cancellationToken))
            .Select(x => new RotationPlanEntry(Guid.NewGuid(), id, x.FieldId, x.SeasonId, x.Crop, x.Notes)).ToArray();
        db.RotationPlans.Add(replacement);
        db.RotationPlanEntries.AddRange(entries);
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationPlan), id, source.FarmId,
            "RevisionCreated", new { replacement.Id, replacement.PreviousPlanId, replacement.Revision }, now);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return UseCaseResults.Conflict(new { code = "revision_conflict", message = "A concurrent revision was created; reload and retry." }); }
        return UseCaseResults.Created($"/api/v1/crop-planning/rotation-plans/{id}",
            await RotationPlanning.BuildDetailAsync(db, replacement, cancellationToken));
    }
}
