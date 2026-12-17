using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Identity;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

/// <summary>
/// The provider-neutral OAuth connection pieces shared by the API (connect flow) and the Worker (adapters):
/// state protection, the token endpoint client, the in-memory access-token cache and the access-token source.
/// Provider profiles (<see cref="IOAuthProviderProfile"/>) are registered by each provider's own extension.
/// Requires Data Protection to be configured with the key ring shared by API and Worker.
/// </summary>
public static class OAuthConnectionServiceCollectionExtensions
{
    public static IServiceCollection AddMurimiOSOAuthConnections(this IServiceCollection services)
    {
        services.TryAddSingleton<IntegrationCredentialProtector>();
        services.TryAddSingleton<IIntegrationCredentialProtector>(provider => provider.GetRequiredService<IntegrationCredentialProtector>());
        services.TryAddSingleton<IOAuthAccessTokenCache, OAuthAccessTokenCache>();
        services.TryAddSingleton<IOAuthStateProtector, OAuthStateProtector>();
        services.AddHttpClient<OAuthTokenEndpointClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MurimiOS/1.0");
        });
        services.TryAddScoped<IProviderAccessTokenSource, OAuthAccessTokenService>();
        return services;
    }
}
