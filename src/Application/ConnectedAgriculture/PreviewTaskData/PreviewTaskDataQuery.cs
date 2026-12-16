using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.PreviewTaskData;

public sealed record PreviewTaskDataQuery(Guid taskFileId) : IRequest<UseCaseResult>;
