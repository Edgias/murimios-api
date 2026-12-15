using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.DownloadTaskData;

public sealed record DownloadTaskDataQuery(Guid taskFileId) : IRequest<UseCaseResult>;
