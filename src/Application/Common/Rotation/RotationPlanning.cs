using System.Diagnostics;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.ReferenceCatalogue;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Rotation;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using CropPlanStatus = global::EdgIQ.MurimiOS.Domain.CropPlan.CropPlanStatus;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;
using SyncChange = global::EdgIQ.MurimiOS.Domain.SyncClient.SyncChange;

public sealed record RotationRuleResponse(Guid Id, Guid RuleId, int Version, string Name, RotationRuleKind Kind,
    RotationRuleSeverity Severity, RotationSubjectType SubjectType, string Subject,
    RotationSubjectType? FollowingSubjectType, string? FollowingSubject, int? Seasons, string? Notes,
    RotationRuleStatus Status, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset? EndedAt, string? EndedBy);

public sealed record RotationPlanEntryRequest(Guid FieldId, Guid SeasonId, string? Crop, string? Notes);

public sealed record RotationPlanSummaryResponse(Guid Id, Guid PlanningGroupId, Guid FarmId, string Name, int Revision,
    Guid? PreviousPlanId, RotationPlanStatus Status, int FieldCount, int SeasonCount, DateTimeOffset DraftedAt,
    DateTimeOffset? ApprovedAt, string? ApprovedBy, DateTimeOffset? SupersededAt, Guid? SupersededByPlanId);

public sealed record RotationPlanEntryResponse(Guid Id, Guid FieldId, Guid SeasonId, string Season, DateOnly SeasonStartsOn,
    string? Crop, bool Fallow, string? Notes);

public sealed record RotationPlanDetailResponse(RotationPlanSummaryResponse Plan, IReadOnlyList<RotationPlanEntryResponse> Entries);

public sealed record RotationViolationSeasonResponse(Guid SeasonId, string Season, DateOnly StartsOn, bool Planned, string? Crop);

public sealed record RotationViolationResponse(Guid RuleId, int RuleVersion, string RuleName, RotationRuleKind Kind,
    RotationRuleSeverity Severity, Guid FieldId, IReadOnlyList<RotationViolationSeasonResponse> Seasons, string Message);

public sealed record RotationEvaluationResponse(bool HasBlockingViolations, int BlockingCount, int WarningCount,
    int RulesEvaluated, IReadOnlyList<RotationViolationResponse> Violations);

public sealed record RotationPlanApprovalResponse(RotationPlanSummaryResponse Plan, RotationEvaluationResponse Evaluation);

/// <summary>Loads rules, crop families and field history for the rotation use cases, and maps their responses.</summary>
public static class RotationPlanning
{
    public static async Task<RotationRuleDefinition[]> LoadActiveRulesAsync(IPlatformDbContext db, CancellationToken cancellationToken) =>
        (await db.RotationRules.AsNoTracking().Where(x => x.Status == RotationRuleStatus.Active)
            .OrderBy(x => x.Name).ThenBy(x => x.RuleId).ToArrayAsync(cancellationToken))
        .Select(x => x.ToDefinition()).ToArray();

    /// <summary>Crop families from the tenant's effective "crops" catalogues, keyed by item code and item name.</summary>
    public static async Task<CropFamilyLookup> LoadCropFamiliesAsync(IPlatformDbContext db, DateOnly today, CancellationToken cancellationToken)
    {
        var items = await (from item in db.ReferenceCatalogueItems.AsNoTracking()
            join catalogue in db.ReferenceCatalogues.AsNoTracking() on item.CatalogueId equals catalogue.Id
            where catalogue.Key == CropFamilies.CatalogueKey
                && catalogue.EffectiveFrom <= today && (catalogue.EffectiveTo == null || catalogue.EffectiveTo >= today)
                && item.EffectiveFrom <= today && (item.EffectiveTo == null || item.EffectiveTo >= today)
            orderby catalogue.EffectiveFrom descending, item.Code
            select new { item.Code, item.Name, item.AttributesJson }).ToArrayAsync(cancellationToken);
        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var item in items)
        {
            string? family;
            try { family = CropFamilies.FromAttributes(item.AttributesJson); }
            catch (ArgumentException) { family = null; }
            catch (JsonException) { family = null; }
            if (family is null) continue;
            pairs.Add(new(item.Code, family));
            pairs.Add(new(item.Name, family));
        }

        return new CropFamilyLookup(pairs);
    }

    /// <summary>
    /// Builds one timeline per field over every season of the farm. History is the crops of approved crop plans
    /// and recorded crop zones; a planned entry replaces history for its field and season.
    /// </summary>
    public static async Task<FieldRotationTimeline[]> BuildTimelinesAsync(IPlatformDbContext db, Guid farmId,
        IReadOnlyCollection<Guid> fieldIds, IReadOnlyDictionary<(Guid FieldId, Guid SeasonId), IReadOnlyList<string>> planned,
        Guid? excludeCropPlanId, CancellationToken cancellationToken)
    {
        Guid[] fields = fieldIds.Distinct().ToArray();
        var seasons = await db.GrowingSeasons.AsNoTracking().Where(x => x.FarmId == farmId)
            .OrderBy(x => x.StartsOn).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Name, x.StartsOn }).ToArrayAsync(cancellationToken);
        var allocations = await (from allocation in db.CropPlanAllocations.AsNoTracking()
            join plan in db.CropPlans.AsNoTracking() on allocation.PlanId equals plan.Id
            where plan.FarmId == farmId && plan.Status == CropPlanStatus.Approved && fields.Contains(allocation.FieldId)
                && (excludeCropPlanId == null || plan.Id != excludeCropPlanId)
            select new { allocation.FieldId, plan.SeasonId, allocation.Crop }).ToArrayAsync(cancellationToken);
        var zones = await db.CropZones.AsNoTracking().Where(x => fields.Contains(x.FieldId))
            .Select(x => new { x.FieldId, x.SeasonId, x.Crop }).ToArrayAsync(cancellationToken);
        Dictionary<(Guid, Guid), string[]> history = allocations.Select(x => (x.FieldId, x.SeasonId, x.Crop))
            .Concat(zones.Select(x => (x.FieldId, x.SeasonId, x.Crop)))
            .GroupBy(x => (x.FieldId, x.SeasonId))
            .ToDictionary(group => group.Key, group => group.Select(x => x.Crop.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());

        return fields.Select(fieldId => new FieldRotationTimeline(fieldId, seasons.Select(season =>
        {
            if (planned.TryGetValue((fieldId, season.Id), out IReadOnlyList<string>? crops))
                return new RotationSlot(season.Id, season.Name, season.StartsOn, RotationSlotState.Planned, crops);
            return history.TryGetValue((fieldId, season.Id), out string[]? recorded)
                ? new RotationSlot(season.Id, season.Name, season.StartsOn, RotationSlotState.Recorded, recorded)
                : RotationSlot.Unrecorded(season.Id, season.Name, season.StartsOn);
        }).ToArray())).ToArray();
    }

    /// <summary>Evaluates planned crops for a farm against the tenant's active rules and the fields' history.</summary>
    public static async Task<RotationEvaluationResponse> EvaluateAsync(IPlatformDbContext db, Guid farmId,
        IReadOnlyDictionary<(Guid FieldId, Guid SeasonId), IReadOnlyList<string>> planned, Guid? excludeCropPlanId,
        DateOnly today, CancellationToken cancellationToken)
    {
        RotationRuleDefinition[] rules = await LoadActiveRulesAsync(db, cancellationToken);
        if (rules.Length == 0 || planned.Count == 0) return ToResponse(new RotationEvaluation([]), rules.Length);
        CropFamilyLookup families = await LoadCropFamiliesAsync(db, today, cancellationToken);
        FieldRotationTimeline[] timelines = await BuildTimelinesAsync(db, farmId, planned.Keys.Select(x => x.FieldId).ToArray(),
            planned, excludeCropPlanId, cancellationToken);
        return ToResponse(RotationRuleEvaluator.Evaluate(rules, timelines, families), rules.Length);
    }

    public static Dictionary<(Guid FieldId, Guid SeasonId), IReadOnlyList<string>> Planned(IEnumerable<RotationPlanEntry> entries) =>
        entries.GroupBy(x => (x.FieldId, x.SeasonId)).ToDictionary(group => group.Key,
            group => (IReadOnlyList<string>)group.Where(x => x.Crop is not null).Select(x => x.Crop!).ToArray());

    public static RotationEvaluationResponse ToResponse(RotationEvaluation evaluation, int rulesEvaluated) => new(
        evaluation.HasBlockingViolations,
        evaluation.Violations.Count(x => x.Severity == RotationRuleSeverity.Blocking),
        evaluation.Violations.Count(x => x.Severity == RotationRuleSeverity.Warning),
        rulesEvaluated,
        evaluation.Violations.Select(x => new RotationViolationResponse(x.RuleId, x.RuleVersion, x.RuleName, x.Kind,
            x.Severity, x.FieldId, x.Seasons.Select(s => new RotationViolationSeasonResponse(s.SeasonId, s.SeasonName,
                s.StartsOn, s.Planned, s.Crop)).ToArray(), x.Message)).ToArray());

    public static RotationRuleResponse ToResponse(RotationRule rule) => new(rule.Id, rule.RuleId, rule.RuleVersion,
        rule.Name, rule.Kind, rule.Severity, rule.SubjectType, rule.Subject, rule.FollowingSubjectType,
        rule.FollowingSubject, rule.Seasons, rule.Notes, rule.Status, rule.CreatedAt, rule.CreatedBy, rule.EndedAt, rule.EndedBy);

    public static RotationPlanSummaryResponse ToSummary(RotationPlan plan, IReadOnlyCollection<RotationPlanEntry> entries) => new(
        plan.Id, plan.PlanningGroupId, plan.FarmId, plan.Name, plan.Revision, plan.PreviousPlanId, plan.Status,
        entries.Select(x => x.FieldId).Distinct().Count(), entries.Select(x => x.SeasonId).Distinct().Count(),
        plan.DraftedAt, plan.ApprovedAt, plan.ApprovedBy, plan.SupersededAt, plan.SupersededByPlanId);

    public static async Task<RotationPlanDetailResponse> BuildDetailAsync(IPlatformDbContext db, RotationPlan plan,
        CancellationToken cancellationToken)
    {
        RotationPlanEntry[] entries = await db.RotationPlanEntries.AsNoTracking().Where(x => x.PlanId == plan.Id)
            .ToArrayAsync(cancellationToken);
        Guid[] seasonIds = entries.Select(x => x.SeasonId).Distinct().ToArray();
        var seasons = await db.GrowingSeasons.AsNoTracking().Where(x => seasonIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.StartsOn }).ToDictionaryAsync(x => x.Id, cancellationToken);
        return new RotationPlanDetailResponse(ToSummary(plan, entries), entries
            .OrderBy(x => x.FieldId).ThenBy(x => seasons[x.SeasonId].StartsOn)
            .Select(x => new RotationPlanEntryResponse(x.Id, x.FieldId, x.SeasonId, seasons[x.SeasonId].Name,
                seasons[x.SeasonId].StartsOn, x.Crop, x.IsFallow, x.Notes)).ToArray());
    }

    /// <summary>
    /// Turns entry requests into entries after checking that every field and season belongs to the farm.
    /// Returns an error message instead when they do not.
    /// </summary>
    public static async Task<(RotationPlanEntry[] Entries, string? Error)> CreateEntriesAsync(IPlatformDbContext db,
        Guid farmId, Guid planId, IReadOnlyCollection<RotationPlanEntryRequest>? requests, CancellationToken cancellationToken)
    {
        if (requests is null || requests.Count == 0) return ([], "A rotation plan needs at least one entry.");
        Guid[] fieldIds = requests.Select(x => x.FieldId).Distinct().ToArray();
        Guid[] seasonIds = requests.Select(x => x.SeasonId).Distinct().ToArray();
        int fields = await db.FarmFields.CountAsync(x => fieldIds.Contains(x.Id) && x.FarmId == farmId, cancellationToken);
        int seasons = await db.GrowingSeasons.CountAsync(x => seasonIds.Contains(x.Id) && x.FarmId == farmId, cancellationToken);
        if (fields != fieldIds.Length) return ([], "Every field must belong to the plan's farm.");
        if (seasons != seasonIds.Length) return ([], "Every season must belong to the plan's farm.");
        try
        {
            RotationPlanEntry[] entries = requests.Select(x => new RotationPlanEntry(Guid.NewGuid(), planId, x.FieldId,
                x.SeasonId, x.Crop, x.Notes)).ToArray();
            RotationPlan.ValidateEntries(entries);
            return (entries, null);
        }
        catch (ArgumentException exception) { return ([], exception.Message); }
    }

    public static void AddLifecycleRecords(IPlatformDbContext db, ITenantContext tenant, IRequestActorContext actor,
        UseCaseContext context, string entityType, Guid entityId, Guid? farmId, string action, object payload, DateTimeOffset now)
    {
        string json = JsonSerializer.Serialize(payload);
        if (farmId is { } farm) db.SyncChanges.Add(new SyncChange(tenant.TenantId, farm, entityType, entityId, action, json, now));
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
            action, entityType, entityId, farmId, actor.ScopeOrganisationNodeId, json,
            Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
    }
}
