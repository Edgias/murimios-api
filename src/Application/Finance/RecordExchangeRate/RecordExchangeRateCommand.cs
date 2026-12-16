using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Finance.RecordExchangeRate;

public sealed record RecordExchangeRateCommand(RecordExchangeRateRequest request) : IRequest<UseCaseResult>;
