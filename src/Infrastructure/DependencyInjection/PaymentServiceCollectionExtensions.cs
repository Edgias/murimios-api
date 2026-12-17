using System.Reflection;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Infrastructure.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

public static class PaymentServiceCollectionExtensions
{
    /// <summary>
    /// Registers the providers listed in <c>Payments:Provider</c> (the platform default) and
    /// <c>Payments:Providers</c>, each through its adapter's <see cref="IPaymentProviderRegistration"/>.
    /// Unknown keys and invalid configuration stop the host at startup; secrets are never logged.
    /// </summary>
    public static IServiceCollection AddMurimiOSPayments(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        var options = new PaymentOptions();
        configuration.GetSection(PaymentOptions.SectionName).Bind(options);
        options.Validate();
        services.AddOptions<PaymentOptions>().Bind(configuration.GetSection(PaymentOptions.SectionName));
        services.AddSingleton<PaymentProviders>();

        IReadOnlyDictionary<string, IPaymentProviderRegistration> registrations = DiscoverRegistrations();
        foreach (string key in options.RegisteredProviderNames)
        {
            if (!registrations.TryGetValue(key, out IPaymentProviderRegistration? registration))
                throw new InvalidOperationException($"Unsupported payment provider '{key}' in Payments:Provider or Payments:Providers.");
            registration.Register(services, configuration, isDevelopment);
        }
        return services;
    }

    /// <summary>Every adapter registration in this assembly, by key.</summary>
    public static IReadOnlyDictionary<string, IPaymentProviderRegistration> DiscoverRegistrations()
    {
        var found = new Dictionary<string, IPaymentProviderRegistration>(StringComparer.Ordinal);
        foreach (Type type in typeof(IPaymentProviderRegistration).Assembly.GetTypes()
            .Where(x => x is { IsClass: true, IsAbstract: false } && typeof(IPaymentProviderRegistration).IsAssignableFrom(x)))
        {
            var registration = (IPaymentProviderRegistration)(Activator.CreateInstance(type)
                ?? throw new InvalidOperationException($"{type.Name} needs a public parameterless constructor."));
            if (!found.TryAdd(registration.Key, registration))
                throw new InvalidOperationException($"Payment provider key '{registration.Key}' has two registrations.");
        }
        return found;
    }
}
