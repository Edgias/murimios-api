using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRevision;

public sealed record CreateRotationRevisionRequest(Guid? Id, string? Name);

public sealed record CreateRotationRevisionCommand(Guid PlanId, CreateRotationRevisionRequest Request) : IRequest<UseCaseResult>;
