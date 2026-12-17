using EdgIQ.MurimiOS.API.Infrastructure;
namespace EdgIQ.MurimiOS.API.Endpoints.ProviderIntegration.SelectProviderAccount;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
internal static class SelectProviderAccountEndpoint
{
    internal static void Map(IEndpointRouteBuilder integrations)
    {
        integrations.MapPut("/connections/{connectionId:guid}/account", async Task<IResult> (Guid connectionId, SelectProviderAccountRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.ProviderIntegration.SelectProviderAccount.SelectProviderAccountCommand(connectionId, new global::EdgIQ.MurimiOS.Application.ProviderIntegration.SelectProviderAccount.SelectProviderAccountRequest(request.AccountId)), cancellationToken)).ToHttpResult()).RequireAuthorization(PlatformPermissions.IntegrationsManage);
    }
}

public sealed record SelectProviderAccountRequest(string AccountId);
