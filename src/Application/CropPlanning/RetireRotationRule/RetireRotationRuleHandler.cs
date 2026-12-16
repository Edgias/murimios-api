using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.RetireRotationRule;

public sealed class RetireRotationRuleHandler(IPlatformDbContext db, IRequestActorContext actor, ITenantContext tenant,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<RetireRotationRuleCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(RetireRotationRuleCommand message, CancellationToken cancellationToken)
    {
        RotationRule[] versions = await db.RotationRules.Where(x => x.RuleId == message.RuleId).ToArrayAsync(cancellationToken);
        if (versions.Length == 0) return UseCaseResults.NotFound();
        RotationRule? active = versions.SingleOrDefault(x => x.Status == RotationRuleStatus.Active);
        if (active is null)
            return UseCaseResults.Conflict(new { code = "rotation_rule_retired", message = "The rotation rule is already retired." });
        DateTimeOffset now = clock.GetUtcNow();
        active.Retire(now, actor.Subject);
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationRule), active.Id, null,
            "RuleRetired", new { active.RuleId, active.RuleVersion }, now);
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.Ok(RotationPlanning.ToResponse(active));
    }
}
