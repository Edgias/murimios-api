using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

/// <summary>John Deere Operations Center connector (task 20). Call after <c>AddMurimiOSOAuthConnections</c>.</summary>
public static class JohnDeereServiceCollectionExtensions
{
    public static IServiceCollection AddMurimiOSJohnDeere(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JohnDeereOptions>().Bind(configuration.GetSection(JohnDeereOptions.Section))
            .Validate(options => options.MaxRequestsPerRun is >= 1 and <= 500, "Integrations:JohnDeere:MaxRequestsPerRun must be 1-500.")
            .Validate(options => new[] { options.ApiBaseUrl, options.EquipmentApiBaseUrl, options.AempBaseUrl }
                .All(url => Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps), "John Deere base URLs must be HTTPS.");
        services.AddHttpClient<JohnDeereApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MurimiOS/1.0");
        });
        services.AddScoped<IOAuthProviderProfile, JohnDeereOAuthProfile>();
        services.AddScoped<IProviderAccountDirectory, JohnDeereAccountDirectory>();
        services.AddScoped<IMachineryTaskFileTransfer, JohnDeereTaskFileTransfer>();
        services.AddScoped<JohnDeereMachineryAdapter>();
        services.AddScoped<IProviderAdapter>(provider => provider.GetRequiredService<JohnDeereMachineryAdapter>());
        return services;
    }
}
