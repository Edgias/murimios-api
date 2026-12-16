using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Infrastructure.Payments.Fake;
using EdgIQ.MurimiOS.Infrastructure.Payments.Stripe;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

public static class PaymentServiceCollectionExtensions
{
    /// <summary>
    /// Registers the provider chosen by <c>Payments:Provider</c>: <c>stripe</c>, <c>fake</c> (Development only)
    /// or none. Invalid configuration stops the host at startup; secrets are never logged.
    /// </summary>
    public static IServiceCollection AddMurimiOSPayments(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        var options = new PaymentOptions();
        configuration.GetSection(PaymentOptions.SectionName).Bind(options);
        options.Validate();
        services.AddOptions<PaymentOptions>().Bind(configuration.GetSection(PaymentOptions.SectionName));
        services.AddSingleton<PaymentProviders>();

        string provider = options.ProviderName;
        if (provider.Length == 0) return services;
        if (provider == StripeEventMapper.ProviderName)
        {
            var stripe = new StripePaymentOptions();
            configuration.GetSection(StripePaymentOptions.SectionName).Bind(stripe);
            stripe.Validate();
            services.AddSingleton(stripe);
            services.AddHttpClient(StripeEventMapper.ProviderName, client => client.Timeout = TimeSpan.FromSeconds(80));
            services.AddSingleton<IPaymentProvider>(sp => new StripePaymentProvider(stripe,
                StripePaymentProvider.CreateClient(stripe, sp.GetRequiredService<IHttpClientFactory>().CreateClient(StripeEventMapper.ProviderName)),
                sp.GetRequiredService<ILogger<StripePaymentProvider>>()));
        }
        else if (provider == FakePaymentProvider.ProviderName)
        {
            if (!isDevelopment) throw new InvalidOperationException("Payments:Provider 'fake' is only allowed in Development.");
            var fake = new FakePaymentOptions();
            configuration.GetSection(FakePaymentOptions.SectionName).Bind(fake);
            services.AddSingleton(sp => new FakePaymentProvider(fake, sp.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<FakePaymentProvider>());
        }
        else
        {
            throw new InvalidOperationException($"Unsupported Payments:Provider '{options.Provider}'.");
        }
        return services;
    }
}
