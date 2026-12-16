using System.Diagnostics;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Analytics.CreatePractice;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using PracticeDefinition = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeDefinition;

public sealed class CreatePracticeHandler(
    IPlatformDbContext db,
    ITenantContext tenant,
    IRequestActorContext actor,
    TimeProvider clock,
    UseCaseContext context) : IRequestHandler<CreatePracticeCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(CreatePracticeCommand message, CancellationToken cancellationToken)
    {
        CreatePracticeRequest request = message.request;
        DateTimeOffset now = clock.GetUtcNow();
        PracticeDefinition definition;
        try
        {
            Guid id = request.Id is { } value && value != Guid.Empty ? value : Guid.NewGuid();
            definition = new PracticeDefinition(id, request.Category, request.Code, request.Name,
                request.Description, actor.Subject, now);
        }
        catch (ArgumentException exception)
        {
            return UseCaseResults.BadRequest(new { code = "practice_invalid", message = exception.Message });
        }

        bool exists = await db.PracticeDefinitions.AnyAsync(
            x => x.Category == definition.Category && x.Code == definition.Code,
            cancellationToken);
        if (exists)
        {
            return UseCaseResults.Conflict(new
            {
                code = "practice_conflict",
                message = $"{definition.Category}/{definition.Code} already exists."
            });
        }

        db.PracticeDefinitions.Add(definition);
        string changes = JsonSerializer.Serialize(new { definition.Category, definition.Code, definition.Name });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
            "PracticeCreated", nameof(PracticeDefinition), definition.Id, null, actor.ScopeOrganisationNodeId, changes,
            Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            return UseCaseResults.Conflict(new
            {
                code = "practice_conflict",
                message = exception.InnerException?.Message ?? exception.Message
            });
        }

        return UseCaseResults.Created($"/api/v1/analytics/practices?category={definition.Category}", new PracticeCatalogueEntry(
            definition.Category, definition.Code, definition.Name, definition.Description, false, null));
    }
}
