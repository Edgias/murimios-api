using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.EvaluateRotationPlan;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class EvaluateRotationPlanHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, TimeProvider clock)
    : IRequestHandler<EvaluateRotationPlanQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(EvaluateRotationPlanQuery message, CancellationToken cancellationToken)
    {
        RotationPlan? plan = await db.RotationPlans.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.PlanId, cancellationToken);
        if (plan is null || !await scope.CanAccessFarmAsync(plan.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        RotationPlanEntry[] entries = await db.RotationPlanEntries.AsNoTracking().Where(x => x.PlanId == plan.Id).ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(await RotationPlanning.EvaluateAsync(db, plan.FarmId, RotationPlanning.Planned(entries), null,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken));
    }
}
