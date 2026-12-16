using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ListRotationPlans;

public sealed record ListRotationPlansQuery(Guid FarmId) : IRequest<UseCaseResult>;
