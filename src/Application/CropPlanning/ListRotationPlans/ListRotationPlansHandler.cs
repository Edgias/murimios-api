using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ListRotationPlans;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class ListRotationPlansHandler(IPlatformDbContext db, IOrganisationScopeAccess scope) : IRequestHandler<ListRotationPlansQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListRotationPlansQuery message, CancellationToken cancellationToken)
    {
        if (!await scope.CanAccessFarmAsync(message.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        RotationPlan[] plans = await db.RotationPlans.AsNoTracking().Where(x => x.FarmId == message.FarmId)
            .OrderByDescending(x => x.DraftedAt).ToArrayAsync(cancellationToken);
        Guid[] planIds = plans.Select(x => x.Id).ToArray();
        RotationPlanEntry[] entries = await db.RotationPlanEntries.AsNoTracking().Where(x => planIds.Contains(x.PlanId))
            .ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(plans.Select(plan => RotationPlanning.ToSummary(plan,
            entries.Where(x => x.PlanId == plan.Id).ToArray())).ToArray());
    }
}
