using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ApproveRotationPlan;

public sealed record ApproveRotationPlanCommand(Guid PlanId) : IRequest<UseCaseResult>;
