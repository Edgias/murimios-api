using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.CropPlanning.ListRotationRules;

public sealed record ListRotationRulesQuery(bool IncludeHistory) : IRequest<UseCaseResult>;
