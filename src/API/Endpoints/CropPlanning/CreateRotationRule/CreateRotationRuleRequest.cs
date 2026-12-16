using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.CreateRotationRule;

public sealed record CreateRotationRuleRequest(Guid? RuleId, string Name, RotationRuleKind Kind, RotationRuleSeverity Severity,
    RotationSubjectType SubjectType, string Subject, RotationSubjectType? FollowingSubjectType, string? FollowingSubject,
    int? Seasons, string? Notes);
