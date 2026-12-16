using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Analytics.ListPractices;

public sealed record ListPracticesQuery(string? category) : IRequest<UseCaseResult>;
