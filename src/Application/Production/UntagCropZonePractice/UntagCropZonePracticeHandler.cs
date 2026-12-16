using System.Diagnostics;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Production.UntagCropZonePractice;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using CropZonePractice = global::EdgIQ.MurimiOS.Domain.ManagementPractice.CropZonePractice;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

/// <summary>
/// Removes a crop zone's practice for one category, so later projections report it as unspecified. Runs that
/// already captured the practice keep it.
/// </summary>
public sealed class UntagCropZonePracticeHandler(
    IPlatformDbContext db,
    IOrganisationScopeAccess scope,
    ITenantContext tenant,
    IRequestActorContext actor,
    TimeProvider clock,
    UseCaseContext context) : IRequestHandler<UntagCropZonePracticeCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(UntagCropZonePracticeCommand message, CancellationToken cancellationToken)
    {
        Guid? farmId = await ManagementPractices.FindCropZoneFarmAsync(db, message.cropZoneId, cancellationToken);
        if (farmId is null || !await scope.CanAccessFarmAsync(farmId.Value, cancellationToken))
        {
            return UseCaseResults.NotFound();
        }

        string category = message.category?.Trim().ToLowerInvariant() ?? string.Empty;
        CropZonePractice? tag = await db.CropZonePractices
            .SingleOrDefaultAsync(x => x.CropZoneId == message.cropZoneId && x.Category == category, cancellationToken);
        if (tag is null)
        {
            return UseCaseResults.NotFound();
        }

        DateTimeOffset now = clock.GetUtcNow();
        db.CropZonePractices.Remove(tag);
        string changes = JsonSerializer.Serialize(new { tag.CropZoneId, tag.Category, removedPracticeCode = tag.PracticeCode });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
            "PracticeUntagged", nameof(CropZonePractice), tag.Id, farmId, actor.ScopeOrganisationNodeId, changes,
            Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "Production.CropZonePracticeUntagged",
            JsonSerializer.Serialize(new { farmId, tag.CropZoneId, tag.Category }), now));
        await db.SaveChangesAsync(cancellationToken);

        return UseCaseResults.NoContent();
    }
}
