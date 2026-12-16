using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.RetireRotationRule;

public sealed record RetireRotationRuleCommand(Guid RuleId) : IRequest<UseCaseResult>;
