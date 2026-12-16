using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

/// <summary>
/// QuickBooks Online (provider code <c>quickbooks-online</c>): the OAuth profile and ledger client used by the
/// API's connect, mapping and push routes, and, in the Worker, the scheduled accounting pull adapter.
/// Call after <see cref="OAuthConnectionServiceCollectionExtensions.AddMurimiOSOAuthConnections"/>.
/// </summary>
public static class QuickBooksServiceCollectionExtensions
{
    public static IServiceCollection AddMurimiOSQuickBooks(this IServiceCollection services, IConfiguration configuration, bool includeIngestionAdapter)
    {
        services.AddOptions<QuickBooksOptions>()
            .Bind(configuration.GetSection(QuickBooksOptions.SectionName))
            .Validate(options => { try { options.Validate(); return true; } catch (InvalidOperationException) { return false; } },
                "QuickBooks configuration is invalid.")
            .ValidateOnStart();
        services.AddHttpClient<QuickBooksApiClient>(client =>
        {
            // Intuit times requests out at 45 seconds; leave room for one slow answer.
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MurimiOS/1.0");
        });
        services.AddTransient<IAccountingLedgerClient>(provider => provider.GetRequiredService<QuickBooksApiClient>());
        services.AddScoped<IOAuthProviderProfile, QuickBooksOAuthProfile>();
        if (includeIngestionAdapter)
        {
            services.AddScoped<QuickBooksAccountingAdapter>();
            services.AddScoped<IProviderAdapter>(provider => provider.GetRequiredService<QuickBooksAccountingAdapter>());
        }
        return services;
    }
}
