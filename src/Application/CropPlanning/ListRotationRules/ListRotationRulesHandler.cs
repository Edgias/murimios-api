using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ListRotationRules;

public sealed class ListRotationRulesHandler(IPlatformDbContext db) : IRequestHandler<ListRotationRulesQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListRotationRulesQuery message, CancellationToken cancellationToken)
    {
        IQueryable<RotationRule> query = db.RotationRules.AsNoTracking();
        if (!message.IncludeHistory) query = query.Where(x => x.Status == RotationRuleStatus.Active);
        RotationRule[] rules = await query.OrderBy(x => x.Name).ThenBy(x => x.RuleId).ThenByDescending(x => x.RuleVersion)
            .ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(rules.Select(RotationPlanning.ToResponse).ToArray());
    }
}
