using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Common.Payments;

/// <summary>
/// The provider registry: every <see cref="IPaymentProvider"/> registered by dependency injection, found by its
/// key. Which provider serves a tenant is decided by routing (<see cref="PaymentRouting"/>), not here.
/// </summary>
public sealed class PaymentProviders
{
    private readonly IPaymentProvider[] registered;

    public PaymentProviders(IEnumerable<IPaymentProvider> providers, IOptions<PaymentOptions> options)
    {
        registered = providers.ToArray();
        Options = options.Value;
        foreach (IGrouping<string, IPaymentProvider> duplicate in registered.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
            throw new InvalidOperationException($"Payment provider key '{duplicate.Key}' is registered more than once.");
        foreach (IPaymentProvider provider in registered) provider.Capabilities.Validate(provider.Name);
    }

    public PaymentOptions Options { get; }

    public IReadOnlyList<IPaymentProvider> All => registered;

    public bool Any => registered.Length > 0;

    /// <summary>The platform default from <c>Payments:Provider</c>, used when no routing row matches.</summary>
    public IPaymentProvider? Default => Options.Enabled ? Find(Options.ProviderName) : null;

    public IPaymentProvider? Find(string? name) => string.IsNullOrWhiteSpace(name)
        ? null
        : registered.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class PaymentOutbox
{
    /// <summary>Outbox message type that makes the Worker process a stored webhook event.</summary>
    public const string WebhookEventReceived = "Payments.WebhookEventReceived";
}

public sealed record PaymentWebhookOutboxPayload(Guid EventRecordId);

public static class PaymentNotifications
{
    public const string Category = "billing";
    public const string ReminderTemplate = "billing-payment-reminder";
    public const string SuspendedTemplate = "billing-subscription-suspended";
}
