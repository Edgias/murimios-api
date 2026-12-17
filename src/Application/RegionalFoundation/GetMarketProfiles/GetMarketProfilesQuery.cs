using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
namespace EdgIQ.MurimiOS.Application.RegionalFoundation.GetMarketProfiles;

public sealed record GetMarketProfilesQuery(string? locale) : IRequest<UseCaseResult>;
