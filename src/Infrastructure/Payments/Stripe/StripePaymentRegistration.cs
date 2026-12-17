using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using EdgIQ.MurimiOS.Application.Common.Payments;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.Stripe;

/// <summary>Registers the Stripe adapter under <c>stripe</c> from <c>Payments:Stripe</c>.</summary>
public sealed class StripePaymentRegistration : IPaymentProviderRegistration
{
    public string Key => StripeEventMapper.ProviderName;

    public void Register(IServiceCollection services, IConfiguration configuration, bool isDevelopment)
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
}
