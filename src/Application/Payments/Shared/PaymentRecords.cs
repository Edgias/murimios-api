using System.Text.Json;
using System.Text.Json.Serialization;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Payments.Shared;

/// <summary>JSON for neutral payment events stored on <c>saas.payment_webhook_events</c>.</summary>
public static class PaymentEventJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(PaymentProviderEvent paymentEvent) => JsonSerializer.Serialize(paymentEvent, Options);

    public static PaymentProviderEvent Deserialize(string json) => JsonSerializer.Deserialize<PaymentProviderEvent>(json, Options)
        ?? throw new InvalidOperationException("The stored payment event is empty.");

    public static string SerializeOutbox(PaymentWebhookOutboxPayload payload) => JsonSerializer.Serialize(payload, Options);

    public static PaymentWebhookOutboxPayload DeserializeOutbox(string json) => JsonSerializer.Deserialize<PaymentWebhookOutboxPayload>(json, Options)
        ?? throw new InvalidOperationException("The payment outbox payload is empty.");
}

/// <summary>
/// Cross-tenant lookups for payments. Each calls a <c>SECURITY DEFINER</c> function in the control database
/// that returns only tenant ids or a flag, so no other tenant's billing data is read through RLS. Callers must
/// be inside <see cref="TenantDatabaseRoutingScope.EnterControlPlane"/>.
/// </summary>
public static class PaymentDirectory
{
    public static async Task<bool> EventExistsAsync(IPlatformDbContext db, string provider, string eventId, CancellationToken cancellationToken)
        => (await db.Database.SqlQuery<bool>($"select saas.payment_event_exists({provider}, {eventId}) as \"Value\"").ToListAsync(cancellationToken)).Single();

    /// <summary>The tenant whose billing account (or provider subscription) carries the reference, or null.</summary>
    public static async Task<Guid?> ResolveTenantAsync(IPlatformDbContext db, string provider, string? customerReference, string? subscriptionReference,
        CancellationToken cancellationToken)
        => (await db.Database.SqlQuery<Guid?>($"select saas.resolve_payment_tenant({provider}, {customerReference}, {subscriptionReference}) as \"Value\"")
            .ToListAsync(cancellationToken)).Single();

    /// <summary>Tenants with an open dunning case whose next action is due.</summary>
    public static Task<List<Guid>> TenantsWithDueDunningAsync(IPlatformDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
        => db.Database.SqlQuery<Guid>($"select tenant_id as \"Value\" from saas.due_dunning_tenants({now.ToUniversalTime()})").ToListAsync(cancellationToken);

    /// <summary>Tenants with a MurimiOS-renewed subscription whose period has ended (task 28).</summary>
    public static Task<List<Guid>> TenantsWithDueManagedRenewalsAsync(IPlatformDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
        => db.Database.SqlQuery<Guid>($"select tenant_id as \"Value\" from saas.due_managed_renewal_tenants({now.ToUniversalTime()})").ToListAsync(cancellationToken);

    /// <summary>Tenants with a pending payment request that is due for a status query or has expired (task 28).</summary>
    public static Task<List<Guid>> TenantsWithDuePaymentRequestsAsync(IPlatformDbContext db, DateTimeOffset now, CancellationToken cancellationToken)
        => db.Database.SqlQuery<Guid>($"select tenant_id as \"Value\" from saas.due_payment_request_tenants({now.ToUniversalTime()})").ToListAsync(cancellationToken);

    /// <summary>Tenants with an open billing account at the provider.</summary>
    public static Task<List<Guid>> TenantsBilledByAsync(IPlatformDbContext db, string provider, CancellationToken cancellationToken)
        => db.Database.SqlQuery<Guid>($"select tenant_id as \"Value\" from saas.payment_provider_tenants({provider})").ToListAsync(cancellationToken);
}
