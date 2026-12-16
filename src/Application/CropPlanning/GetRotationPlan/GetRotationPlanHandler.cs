using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.GetRotationPlan;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;

public sealed class GetRotationPlanHandler(IPlatformDbContext db, IOrganisationScopeAccess scope) : IRequestHandler<GetRotationPlanQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(GetRotationPlanQuery message, CancellationToken cancellationToken)
    {
        RotationPlan? plan = await db.RotationPlans.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.PlanId, cancellationToken);
        if (plan is null || !await scope.CanAccessFarmAsync(plan.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        return UseCaseResults.Ok(await RotationPlanning.BuildDetailAsync(db, plan, cancellationToken));
    }
}
