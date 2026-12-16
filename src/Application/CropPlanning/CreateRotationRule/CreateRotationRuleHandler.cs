using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRule;

public sealed class CreateRotationRuleHandler(IPlatformDbContext db, IRequestActorContext actor, ITenantContext tenant,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<CreateRotationRuleCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(CreateRotationRuleCommand message, CancellationToken cancellationToken)
    {
        CreateRotationRuleRequest request = message.Request;
        Guid ruleId = request.RuleId is { } id && id != Guid.Empty ? id : Guid.NewGuid();
        if (await db.RotationRules.AnyAsync(x => x.RuleId == ruleId, cancellationToken))
            return UseCaseResults.Conflict(new { code = "rotation_rule_exists", message = "A rotation rule with this id already exists; add a version instead." });
        DateTimeOffset now = clock.GetUtcNow();
        RotationRule rule;
        try
        {
            rule = new RotationRule(Guid.NewGuid(), ruleId, 1, request.Name, request.Kind, request.Severity,
                request.SubjectType, request.Subject, request.FollowingSubjectType, request.FollowingSubject,
                request.Seasons, request.Notes, now, actor.Subject);
        }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "rotation_rule_invalid", message = ex.Message }); }

        db.RotationRules.Add(rule);
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationRule), rule.Id, null,
            "RuleCreated", new { rule.RuleId, rule.RuleVersion, rule.Name, rule.Kind, rule.Severity }, now);
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.Created($"/api/v1/crop-planning/rotation-rules/{rule.RuleId}", RotationPlanning.ToResponse(rule));
    }
}
