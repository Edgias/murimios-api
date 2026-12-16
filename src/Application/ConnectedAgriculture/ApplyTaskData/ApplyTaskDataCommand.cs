using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.ApplyTaskData;

/// <summary>Applies the listed tasks (all ready tasks when TaskIds is empty), with optional reviewer overrides.</summary>
public sealed record ApplyTaskDataRequest(IReadOnlyList<string>? TaskIds, IReadOnlyList<TaskDataOverride>? Overrides);

public sealed record ApplyTaskDataCommand(Guid taskFileId, ApplyTaskDataRequest request) : IRequest<UseCaseResult>;
