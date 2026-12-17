using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.DeliverTaskFile;

public sealed record DeliverTaskFileCommand(Guid connectionId, Guid taskFileId) : IRequest<UseCaseResult>;

public sealed record TaskFileDeliveryResponse(Guid TaskFileId, Guid ConnectionId, string ProviderCode, string ExternalFileId,
    DateTimeOffset DeliveredAt, bool AlreadyDelivered, ExchangeStatus Status);
