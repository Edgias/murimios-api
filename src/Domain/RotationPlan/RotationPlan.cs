using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.RotationPlan;

public enum RotationPlanStatus { Draft = 1, Approved = 2, Superseded = 3 }

/// <summary>
/// A named sequence of intended crops for a farm's fields over two or more seasons. Revisioned like
/// <c>CropPlan</c>: revisions share a planning group, and approving one supersedes the group's earlier approval.
/// </summary>
public sealed class RotationPlan : TenantEntity
{
    public const int MinimumSeasons = 2;

    private RotationPlan() { }

    public RotationPlan(Guid id, Guid planningGroupId, Guid farmId, string name, int revision,
        Guid? previousPlanId, DateTimeOffset createdAt, string createdBy) : base(id)
    {
        if (planningGroupId == Guid.Empty || farmId == Guid.Empty)
            throw new ArgumentException("Planning group and farm identifiers are required.");
        if (revision <= 0 || previousPlanId == Guid.Empty)
            throw new ArgumentException("Revision must be positive and a previous plan id must be non-empty when supplied.");
        PlanningGroupId = planningGroupId;
        FarmId = farmId;
        Name = RotationText.Required(name, nameof(name), 200);
        Revision = revision;
        PreviousPlanId = previousPlanId;
        Status = RotationPlanStatus.Draft;
        CreatedBy = RotationText.Required(createdBy, nameof(createdBy), 240);
        DraftedAt = createdAt.ToUniversalTime();
    }

    public Guid PlanningGroupId { get; private set; }
    public Guid FarmId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public int Revision { get; private set; }
    public Guid? PreviousPlanId { get; private set; }
    public RotationPlanStatus Status { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public DateTimeOffset DraftedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset? SupersededAt { get; private set; }
    public Guid? SupersededByPlanId { get; private set; }

    public void EnsureDraft()
    {
        if (Status != RotationPlanStatus.Draft)
            throw new InvalidOperationException("Only a draft rotation plan can be edited.");
    }

    public void Rename(string name)
    {
        EnsureDraft();
        Name = RotationText.Required(name, nameof(name), 200);
    }

    public void Approve(DateTimeOffset at, string actor)
    {
        if (Status != RotationPlanStatus.Draft)
            throw new InvalidOperationException("Only a draft rotation plan can be approved.");
        Status = RotationPlanStatus.Approved;
        ApprovedAt = at.ToUniversalTime();
        ApprovedBy = RotationText.Required(actor, nameof(actor), 240);
    }

    public void Supersede(Guid replacementPlanId, DateTimeOffset at)
    {
        if (Status != RotationPlanStatus.Approved)
            throw new InvalidOperationException("Only an approved rotation plan can be superseded.");
        if (replacementPlanId == Guid.Empty || replacementPlanId == Id)
            throw new ArgumentException("A distinct replacement plan is required.", nameof(replacementPlanId));
        Status = RotationPlanStatus.Superseded;
        SupersededByPlanId = replacementPlanId;
        SupersededAt = at.ToUniversalTime();
    }

    /// <summary>Checks that entries name each field and season once and span at least two seasons.</summary>
    public static void ValidateEntries(IReadOnlyCollection<RotationPlanEntry> entries)
    {
        if (entries.Count == 0)
            throw new ArgumentException("A rotation plan needs at least one entry.", nameof(entries));
        if (entries.GroupBy(x => (x.FieldId, x.SeasonId)).Any(group => group.Count() > 1))
            throw new ArgumentException("Each field can have only one entry per season.", nameof(entries));
        if (entries.Select(x => x.SeasonId).Distinct().Count() < MinimumSeasons)
            throw new ArgumentException($"A rotation plan must cover at least {MinimumSeasons} seasons.", nameof(entries));
    }
}

/// <summary>The intended crop for one field in one season. A null crop means the field is planned fallow.</summary>
public sealed class RotationPlanEntry : TenantEntity
{
    private RotationPlanEntry() { }

    public RotationPlanEntry(Guid id, Guid planId, Guid fieldId, Guid seasonId, string? crop, string? notes) : base(id)
    {
        if (planId == Guid.Empty || fieldId == Guid.Empty || seasonId == Guid.Empty)
            throw new ArgumentException("Plan, field, and season identifiers are required.");
        PlanId = planId;
        FieldId = fieldId;
        SeasonId = seasonId;
        Crop = RotationText.Optional(crop, nameof(crop), RotationText.CropLength);
        Notes = RotationText.Optional(notes, nameof(notes), 1_000);
    }

    public Guid PlanId { get; private set; }
    public Guid FieldId { get; private set; }
    public Guid SeasonId { get; private set; }
    public string? Crop { get; private set; }
    public string? Notes { get; private set; }
    public bool IsFallow => Crop is null;
}
