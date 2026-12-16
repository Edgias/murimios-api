using System.Diagnostics;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Production.TagCropZonePractice;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using CropZonePractice = global::EdgIQ.MurimiOS.Domain.ManagementPractice.CropZonePractice;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using PracticeSuggestion = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeSuggestion;
using PracticeTagSource = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTagSource;
using PracticeTaxonomy = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTaxonomy;

public sealed record CropZonePracticeResponse(
    Guid CropZoneId,
    string Category,
    string PracticeCode,
    PracticeTagSource Source,
    string TaggedBy,
    DateTimeOffset TaggedAt,
    string? Notes);

public sealed class TagCropZonePracticeHandler(
    IPlatformDbContext db,
    IOrganisationScopeAccess scope,
    ITenantContext tenant,
    IRequestActorContext actor,
    TimeProvider clock,
    UseCaseContext context) : IRequestHandler<TagCropZonePracticeCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(TagCropZonePracticeCommand message, CancellationToken cancellationToken)
    {
        Guid? farmId = await ManagementPractices.FindCropZoneFarmAsync(db, message.cropZoneId, cancellationToken);
        if (farmId is null || !await scope.CanAccessFarmAsync(farmId.Value, cancellationToken))
        {
            return UseCaseResults.NotFound();
        }

        string category;
        string practiceCode;
        try
        {
            category = PracticeTaxonomy.NormalizeCode(message.category, "category");
            practiceCode = PracticeTaxonomy.NormalizeCode(message.request.PracticeCode, "practiceCode");
        }
        catch (ArgumentException exception)
        {
            return Bad("crop_zone_practice_invalid", exception.Message);
        }

        PracticeCatalogueEntry[] catalogue = await ManagementPractices.LoadCatalogueAsync(db, cancellationToken);
        if (!catalogue.Any(x => x.Category == category && x.Code == practiceCode))
        {
            return Bad("practice_unknown", $"{category}/{practiceCode} is not in the practice taxonomy.");
        }

        PracticeTagSource source = PracticeTagSource.Explicit;
        if (message.request.AcceptSuggestion)
        {
            IReadOnlyList<PracticeSuggestion> suggestions = await ManagementPractices.SuggestAsync(db, message.cropZoneId, cancellationToken);
            PracticeSuggestion? suggestion = suggestions.SingleOrDefault(x => x.Category == category);
            if (suggestion?.SuggestedCode != practiceCode)
            {
                return Bad("practice_suggestion_mismatch",
                    "Recorded operations do not currently suggest this practice; tag it explicitly instead.");
            }

            source = PracticeTagSource.AcceptedSuggestion;
        }

        DateTimeOffset now = clock.GetUtcNow();
        CropZonePractice? tag = await db.CropZonePractices
            .SingleOrDefaultAsync(x => x.CropZoneId == message.cropZoneId && x.Category == category, cancellationToken);
        string? previousCode = tag?.PracticeCode;
        try
        {
            if (tag is null)
            {
                tag = new CropZonePractice(Guid.NewGuid(), farmId.Value, message.cropZoneId, category, practiceCode,
                    source, actor.Subject, now, message.request.Notes);
                db.CropZonePractices.Add(tag);
            }
            else
            {
                tag.Retag(practiceCode, source, actor.Subject, now, message.request.Notes);
            }
        }
        catch (ArgumentException exception)
        {
            return Bad("crop_zone_practice_invalid", exception.Message);
        }

        string changes = JsonSerializer.Serialize(new
        {
            tag.CropZoneId,
            tag.Category,
            tag.PracticeCode,
            previousPracticeCode = previousCode,
            tag.Source
        });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
            "PracticeTagged", nameof(CropZonePractice), tag.Id, farmId, actor.ScopeOrganisationNodeId, changes,
            Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "Production.CropZonePracticeTagged",
            JsonSerializer.Serialize(new { farmId, tag.CropZoneId, tag.Category, tag.PracticeCode }), now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            return UseCaseResults.Conflict(new
            {
                code = "crop_zone_practice_conflict",
                message = exception.InnerException?.Message ?? exception.Message
            });
        }

        return UseCaseResults.Ok(new CropZonePracticeResponse(tag.CropZoneId, tag.Category, tag.PracticeCode,
            tag.Source, tag.TaggedBy, tag.TaggedAt, tag.Notes));
    }

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });
}
