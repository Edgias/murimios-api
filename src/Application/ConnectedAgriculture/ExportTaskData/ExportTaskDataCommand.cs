using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.ExportTaskData;

public sealed record ExportTaskDataRequest(Guid? Id, Guid EquipmentId);

public sealed record ExportTaskDataCommand(Guid workOrderId, ExportTaskDataRequest request) : IRequest<UseCaseResult>;
