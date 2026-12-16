using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ReviseRotationRule;

public sealed record ReviseRotationRuleRequest(string Name, RotationRuleKind Kind, RotationRuleSeverity Severity,
    RotationSubjectType SubjectType, string Subject, RotationSubjectType? FollowingSubjectType, string? FollowingSubject,
    int? Seasons, string? Notes);
