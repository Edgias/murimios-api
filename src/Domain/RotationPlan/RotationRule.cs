using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Domain.ReferenceCatalogue;

namespace EdgIQ.MurimiOS.Domain.RotationPlan;

public enum RotationRuleKind
{
    /// <summary>The subject may not return to the same field until <c>Seasons</c> seasons later.</summary>
    MinimumReturnInterval = 1,

    /// <summary>The following subject may not be grown in the season straight after the subject.</summary>
    ForbiddenSuccession = 2,

    /// <summary>The subject may not be grown in more than <c>Seasons</c> seasons in a row.</summary>
    MaximumConsecutiveSeasons = 3,

    /// <summary>The season after the subject must be fallow, or grow the following subject when one is set.</summary>
    RequiredBreak = 4
}

public enum RotationRuleSeverity { Warning = 1, Blocking = 2 }

public enum RotationSubjectType { Crop = 1, Family = 2 }

public enum RotationRuleStatus { Active = 1, Superseded = 2, Retired = 3 }

/// <summary>A crop or a crop family that a rotation rule talks about.</summary>
public sealed record RotationSubject(RotationSubjectType Type, string Value)
{
    public static RotationSubject Create(RotationSubjectType type, string? value, string parameter)
    {
        if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(parameter, "Unknown subject type.");
        return type == RotationSubjectType.Family
            ? new RotationSubject(type, CropFamilies.Normalize(value, parameter))
            : new RotationSubject(type, RotationText.Crop(value, parameter));
    }

    public override string ToString() => Type == RotationSubjectType.Family ? $"{Value} family" : Value;
}

/// <summary>
/// One version of a tenant's rotation rule. Every version keeps the stable <see cref="RuleId"/>; changing a rule
/// supersedes the active version and adds the next one, so evaluations can name the exact version they used.
/// </summary>
public sealed class RotationRule : TenantEntity
{
    public const int MaximumSeasons = 20;

    private RotationRule() { }

    public RotationRule(Guid id, Guid ruleId, int version, string name, RotationRuleKind kind,
        RotationRuleSeverity severity, RotationSubjectType subjectType, string subject,
        RotationSubjectType? followingSubjectType, string? followingSubject, int? seasons, string? notes,
        DateTimeOffset createdAt, string createdBy) : base(id)
    {
        if (ruleId == Guid.Empty) throw new ArgumentException("A rule id is required.", nameof(ruleId));
        if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version), "Rule versions start at 1.");
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind), "Unknown rule kind.");
        if (!Enum.IsDefined(severity)) throw new ArgumentOutOfRangeException(nameof(severity), "Unknown rule severity.");
        RotationSubject primary = RotationSubject.Create(subjectType, subject, nameof(subject));
        RotationSubject? following = null;
        if (followingSubjectType is not null || !string.IsNullOrWhiteSpace(followingSubject))
        {
            if (followingSubjectType is null)
                throw new ArgumentException("A following subject needs a subject type.", nameof(followingSubjectType));
            following = RotationSubject.Create(followingSubjectType.Value, followingSubject, nameof(followingSubject));
        }

        switch (kind)
        {
            case RotationRuleKind.MinimumReturnInterval:
                if (seasons is null or < 2 or > MaximumSeasons)
                    throw new ArgumentOutOfRangeException(nameof(seasons), $"A return interval needs 2 to {MaximumSeasons} seasons.");
                if (following is not null)
                    throw new ArgumentException("A return interval rule has no following subject.", nameof(followingSubject));
                break;
            case RotationRuleKind.MaximumConsecutiveSeasons:
                if (seasons is null or < 1 or > MaximumSeasons)
                    throw new ArgumentOutOfRangeException(nameof(seasons), $"A consecutive-season limit needs 1 to {MaximumSeasons} seasons.");
                if (following is not null)
                    throw new ArgumentException("A consecutive-season rule has no following subject.", nameof(followingSubject));
                break;
            case RotationRuleKind.ForbiddenSuccession:
                if (following is null)
                    throw new ArgumentException("A forbidden succession needs the crop or family that may not follow.", nameof(followingSubject));
                if (seasons is not null)
                    throw new ArgumentException("A forbidden succession has no season count.", nameof(seasons));
                break;
            case RotationRuleKind.RequiredBreak:
                if (seasons is not null)
                    throw new ArgumentException("A required break has no season count.", nameof(seasons));
                break;
        }

        RuleId = ruleId;
        RuleVersion = version;
        Name = RotationText.Required(name, nameof(name), 160);
        Kind = kind;
        Severity = severity;
        SubjectType = primary.Type;
        Subject = primary.Value;
        FollowingSubjectType = following?.Type;
        FollowingSubject = following?.Value;
        Seasons = seasons;
        Notes = RotationText.Optional(notes, nameof(notes), 1_000);
        Status = RotationRuleStatus.Active;
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = RotationText.Required(createdBy, nameof(createdBy), 240);
    }

    public Guid RuleId { get; private set; }
    public int RuleVersion { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public RotationRuleKind Kind { get; private set; }
    public RotationRuleSeverity Severity { get; private set; }
    public RotationSubjectType SubjectType { get; private set; }
    public string Subject { get; private set; } = string.Empty;
    public RotationSubjectType? FollowingSubjectType { get; private set; }
    public string? FollowingSubject { get; private set; }
    public int? Seasons { get; private set; }
    public string? Notes { get; private set; }
    public RotationRuleStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public DateTimeOffset? EndedAt { get; private set; }
    public string? EndedBy { get; private set; }

    public void Supersede(DateTimeOffset at, string actor) => End(RotationRuleStatus.Superseded, at, actor);

    public void Retire(DateTimeOffset at, string actor) => End(RotationRuleStatus.Retired, at, actor);

    public RotationRuleDefinition ToDefinition() => new(RuleId, RuleVersion, Name, Kind, Severity,
        new RotationSubject(SubjectType, Subject),
        FollowingSubjectType is { } type && FollowingSubject is not null ? new RotationSubject(type, FollowingSubject) : null,
        Seasons);

    private void End(RotationRuleStatus status, DateTimeOffset at, string actor)
    {
        if (Status != RotationRuleStatus.Active)
            throw new InvalidOperationException("Only the active version of a rotation rule can be changed or retired.");
        Status = status;
        EndedAt = at.ToUniversalTime();
        EndedBy = RotationText.Required(actor, nameof(actor), 240);
    }
}

internal static class RotationText
{
    public const int CropLength = 120;

    public static string Crop(string? value, string parameter) => Required(value, parameter, CropLength);

    public static string Required(string? value, string parameter, int maximum)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximum)
            throw new ArgumentException($"{parameter} is required and cannot exceed {maximum} characters.", parameter);
        return result;
    }

    public static string? Optional(string? value, string parameter, int maximum)
    {
        string? result = value?.Trim();
        if (result?.Length > maximum)
            throw new ArgumentException($"{parameter} cannot exceed {maximum} characters.", parameter);
        return string.IsNullOrEmpty(result) ? null : result;
    }
}
