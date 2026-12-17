using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Common.Payments;

/// <summary>The configured provider. Only one provider is active per deployment.</summary>
public sealed class PaymentProviders(IEnumerable<IPaymentProvider> providers, IOptions<PaymentOptions> options)
{
    private readonly IPaymentProvider[] registered = providers.ToArray();

    public PaymentOptions Options { get; } = options.Value;

    public IPaymentProvider? Active => Options.Enabled ? Find(Options.ProviderName) : null;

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
