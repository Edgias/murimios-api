using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.Payments;

/// <summary>
/// Registers one payment provider adapter under its key (task 28). Each adapter folder has one implementation
/// with a public parameterless constructor; <c>AddMurimiOSPayments</c> finds it by reflection and calls it when
/// the key is listed in <c>Payments:Provider</c> or <c>Payments:Providers</c>. Adding a provider therefore needs
/// no edit to existing code: the adapter class, this registration, configuration and a routing row.
/// </summary>
public interface IPaymentProviderRegistration
{
    /// <summary>The lower-case provider key, equal to the adapter's <c>Name</c>.</summary>
    string Key { get; }

    /// <summary>Binds and validates the adapter's options and registers it as an <c>IPaymentProvider</c> singleton.</summary>
    void Register(IServiceCollection services, IConfiguration configuration, bool isDevelopment);
}
