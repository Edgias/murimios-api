using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRule;

public sealed record CreateRotationRuleRequest(Guid? RuleId, string Name, RotationRuleKind Kind, RotationRuleSeverity Severity,
    RotationSubjectType SubjectType, string Subject, RotationSubjectType? FollowingSubjectType, string? FollowingSubject,
    int? Seasons, string? Notes);

public sealed record CreateRotationRuleCommand(CreateRotationRuleRequest Request) : IRequest<UseCaseResult>;
