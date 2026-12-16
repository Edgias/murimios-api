using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ReviseRotationRule;

public sealed record ReviseRotationRuleRequest(string Name, RotationRuleKind Kind, RotationRuleSeverity Severity,
    RotationSubjectType SubjectType, string Subject, RotationSubjectType? FollowingSubjectType, string? FollowingSubject,
    int? Seasons, string? Notes);

public sealed record ReviseRotationRuleCommand(Guid RuleId, ReviseRotationRuleRequest Request) : IRequest<UseCaseResult>;
