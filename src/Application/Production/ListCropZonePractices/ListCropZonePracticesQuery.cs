using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Production.ListCropZonePractices;

public sealed record ListCropZonePracticesQuery(Guid cropZoneId) : IRequest<UseCaseResult>;
