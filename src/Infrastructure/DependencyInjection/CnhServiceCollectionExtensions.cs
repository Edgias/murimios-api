using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

/// <summary>CNH FieldOps connector (task 21). Call after <c>AddMurimiOSOAuthConnections</c>.</summary>
public static class CnhServiceCollectionExtensions
{
    public static IServiceCollection AddMurimiOSCnhFieldOps(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CnhOptions>().Bind(configuration.GetSection(CnhOptions.Section))
            .Validate(options => options.MaxRequestsPerRun is >= 1 and <= 1_000, "Integrations:Cnh:MaxRequestsPerRun must be 1-1000.")
            .Validate(options => options.MaxOperationFileBytes is >= 1_048_576 and <= 52_428_800, "Integrations:Cnh:MaxOperationFileBytes must be 1-50 MiB.")
            .Validate(options => Uri.TryCreate(options.ApiBaseUrl, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps,
                "Integrations:Cnh:ApiBaseUrl must be HTTPS.");
        services.AddHttpClient<CnhApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(100);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MurimiOS/1.0");
        });
        services.AddScoped<IOAuthProviderProfile, CnhOAuthProfile>();
        services.AddScoped<IProviderAccountDirectory, CnhAccountDirectory>();
        services.AddScoped<IMachineryTaskFileTransfer, CnhTaskFileTransfer>();
        services.AddScoped<CnhMachineryAdapter>();
        services.AddScoped<IProviderAdapter>(provider => provider.GetRequiredService<CnhMachineryAdapter>());
        return services;
    }
}
