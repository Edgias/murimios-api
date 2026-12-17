using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.Fake;

/// <summary>Registers the in-memory card provider under <c>fake</c>. Development only.</summary>
public sealed class FakePaymentRegistration : IPaymentProviderRegistration
{
    public string Key => FakePaymentProvider.ProviderName;

    public void Register(IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        if (!isDevelopment) throw new InvalidOperationException("Payment provider 'fake' is only allowed in Development.");
        var fake = new FakePaymentOptions();
        configuration.GetSection(FakePaymentOptions.SectionName).Bind(fake);
        services.AddSingleton(sp => new FakePaymentProvider(fake, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<FakePaymentProvider>());
    }
}
