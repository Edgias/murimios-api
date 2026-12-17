using EdgIQ.MurimiOS.API.Infrastructure;
namespace EdgIQ.MurimiOS.API.Endpoints.ProviderIntegration.ListProviderAccounts;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
internal static class ListProviderAccountsEndpoint
{
    internal static void Map(IEndpointRouteBuilder integrations)
    {
        integrations.MapGet("/connections/{connectionId:guid}/accounts", async Task<IResult> (Guid connectionId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.ProviderIntegration.ListProviderAccounts.ListProviderAccountsQuery(connectionId), cancellationToken)).ToHttpResult()).RequireAuthorization(PlatformPermissions.IntegrationsManage);
    }
}
