using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.FakeMobileMoney;

/// <summary>
/// Registers <see cref="FakeMobileMoneyProvider"/> under <c>fake-mobile-money</c>. Development only. This file and
/// the provider class are the whole footprint of a provider: a real one copies them.
/// </summary>
public sealed class FakeMobileMoneyRegistration : IPaymentProviderRegistration
{
    public string Key => FakeMobileMoneyProvider.ProviderName;

    public void Register(IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        if (!isDevelopment) throw new InvalidOperationException($"Payment provider '{Key}' is only allowed in Development.");
        var options = new FakeMobileMoneyOptions();
        configuration.GetSection(FakeMobileMoneyOptions.SectionName).Bind(options);
        if (options.RequestLifetimeMinutes is < 1 or > 1_440 || string.IsNullOrWhiteSpace(options.WebhookSecret))
            throw new InvalidOperationException("Payments:FakeMobileMoney needs a webhook secret and a request lifetime of 1 to 1440 minutes.");
        services.AddSingleton(sp => new FakeMobileMoneyProvider(options, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<FakeMobileMoneyProvider>());
    }
}
