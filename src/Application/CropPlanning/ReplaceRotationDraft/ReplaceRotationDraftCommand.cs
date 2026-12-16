using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ReplaceRotationDraft;

public sealed record ReplaceRotationDraftRequest(string? Name, IReadOnlyList<RotationPlanEntryRequest> Entries);

public sealed record ReplaceRotationDraftCommand(Guid PlanId, ReplaceRotationDraftRequest Request) : IRequest<UseCaseResult>;
