using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Production.UntagCropZonePractice;

public sealed record UntagCropZonePracticeCommand(Guid cropZoneId, string category) : IRequest<UseCaseResult>;
