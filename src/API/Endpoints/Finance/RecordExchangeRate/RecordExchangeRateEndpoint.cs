using EdgIQ.MurimiOS.API.Infrastructure;
namespace EdgIQ.MurimiOS.API.Endpoints.Finance.RecordExchangeRate;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
internal static class RecordExchangeRateEndpoint
{
    internal static void Map(IEndpointRouteBuilder finance)
    {
        finance.MapPost("/exchange-rates", async Task<IResult> (RecordExchangeRateRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.Finance.RecordExchangeRate.RecordExchangeRateCommand(new global::EdgIQ.MurimiOS.Application.Finance.RecordExchangeRate.RecordExchangeRateRequest(request.Id, request.BaseCurrency, request.QuoteCurrency, request.Rate, request.EffectiveDate, request.Source, request.SupersedesId, request.CorrectionReason)), cancellationToken)).ToHttpResult()).RequireAuthorization(PlatformPermissions.FinanceWrite);
    }
}
