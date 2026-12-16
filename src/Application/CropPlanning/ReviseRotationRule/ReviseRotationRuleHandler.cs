using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ReviseRotationRule;

public sealed class ReviseRotationRuleHandler(IPlatformDbContext db, IRequestActorContext actor, ITenantContext tenant,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<ReviseRotationRuleCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ReviseRotationRuleCommand message, CancellationToken cancellationToken)
    {
        RotationRule[] versions = await db.RotationRules.Where(x => x.RuleId == message.RuleId).ToArrayAsync(cancellationToken);
        if (versions.Length == 0) return UseCaseResults.NotFound();
        RotationRule? active = versions.SingleOrDefault(x => x.Status == RotationRuleStatus.Active);
        if (active is null)
            return UseCaseResults.Conflict(new { code = "rotation_rule_retired", message = "A retired rotation rule cannot be changed; create a new rule." });
        ReviseRotationRuleRequest request = message.Request;
        DateTimeOffset now = clock.GetUtcNow();
        RotationRule next;
        try
        {
            next = new RotationRule(Guid.NewGuid(), message.RuleId, versions.Max(x => x.RuleVersion) + 1, request.Name,
                request.Kind, request.Severity, request.SubjectType, request.Subject, request.FollowingSubjectType,
                request.FollowingSubject, request.Seasons, request.Notes, now, actor.Subject);
        }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "rotation_rule_invalid", message = ex.Message }); }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        active.Supersede(now, actor.Subject);
        // Save the superseded row first so the one-active-version index never sees two active rows.
        await db.SaveChangesAsync(cancellationToken);
        db.RotationRules.Add(next);
        RotationPlanning.AddLifecycleRecords(db, tenant, actor, context, nameof(RotationRule), next.Id, null,
            "RuleRevised", new { next.RuleId, next.RuleVersion, PreviousVersion = active.RuleVersion, next.Name, next.Kind, next.Severity }, now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException) { return UseCaseResults.Conflict(new { code = "rotation_rule_conflict", message = "The rule changed concurrently; reload and retry." }); }
        return UseCaseResults.Created($"/api/v1/crop-planning/rotation-rules/{next.RuleId}", RotationPlanning.ToResponse(next));
    }
}
