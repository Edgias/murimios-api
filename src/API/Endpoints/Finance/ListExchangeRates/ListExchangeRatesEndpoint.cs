using EdgIQ.MurimiOS.API.Infrastructure;
namespace EdgIQ.MurimiOS.API.Endpoints.Finance.ListExchangeRates;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
internal static class ListExchangeRatesEndpoint
{
    internal static void Map(IEndpointRouteBuilder finance)
    {
        finance.MapGet("/exchange-rates", async Task<IResult> (string? baseCurrency, string? quoteCurrency, DateOnly? from, DateOnly? to, bool? includeSuperseded, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.Finance.ListExchangeRates.ListExchangeRatesQuery(baseCurrency, quoteCurrency, from, to, includeSuperseded ?? false), cancellationToken)).ToHttpResult()).RequireAuthorization(PlatformPermissions.FinanceRead);
    }
}
