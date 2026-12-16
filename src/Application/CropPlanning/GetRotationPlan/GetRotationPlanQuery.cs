using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.GetRotationPlan;

public sealed record GetRotationPlanQuery(Guid PlanId) : IRequest<UseCaseResult>;
