using EdgIQ.MurimiOS.API.Infrastructure;
namespace EdgIQ.MurimiOS.API.Endpoints.ProviderIntegration.CompleteOAuthConnection;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
internal static class CompleteOAuthConnectionEndpoint
{
    internal static void Map(IEndpointRouteBuilder integrations)
    {
        integrations.MapPost("/connections/{connectionId:guid}/oauth/callback", async Task<IResult> (Guid connectionId, CompleteOAuthConnectionRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.ProviderIntegration.CompleteOAuthConnection.CompleteOAuthConnectionCommand(connectionId, new global::EdgIQ.MurimiOS.Application.ProviderIntegration.CompleteOAuthConnection.CompleteOAuthConnectionRequest(request.State, request.Code, request.Parameters)), cancellationToken)).ToHttpResult()).RequireAuthorization(PlatformPermissions.IntegrationsManage);
    }
}

/// <summary>The values the provider appended to the redirect page's URL, posted back by the PWA.</summary>
public sealed record CompleteOAuthConnectionRequest(string State, string Code, Dictionary<string, string>? Parameters);
