using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;

namespace EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationPlan;

public sealed record CreateRotationPlanRequest(Guid? Id, string Name, IReadOnlyList<RotationPlanEntryRequest> Entries);

public sealed record CreateRotationPlanCommand(Guid FarmId, CreateRotationPlanRequest Request) : IRequest<UseCaseResult>;
