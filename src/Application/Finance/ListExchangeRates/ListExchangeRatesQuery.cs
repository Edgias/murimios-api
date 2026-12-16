using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Finance.ListExchangeRates;

public sealed record ListExchangeRatesQuery(string? baseCurrency, string? quoteCurrency, DateOnly? from, DateOnly? to,
    bool includeSuperseded) : IRequest<UseCaseResult>;
