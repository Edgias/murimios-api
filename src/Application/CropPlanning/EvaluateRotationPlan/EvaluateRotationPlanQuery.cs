using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.EvaluateRotationPlan;

public sealed record EvaluateRotationPlanQuery(Guid PlanId) : IRequest<UseCaseResult>;
