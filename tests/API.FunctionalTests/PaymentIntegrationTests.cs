using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.ProcessWebhookEvent;
using EdgIQ.MurimiOS.Application.Payments.RunDunning;
using EdgIQ.MurimiOS.Infrastructure.Payments.Fake;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using PaymentEventType = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentEventType;
using PaymentWebhookEventStatus = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEventStatus;

/// <summary>
/// Task 18 end to end on PostgreSQL with the fake provider: hosted checkout, signed webhooks stored once and
/// processed in the tenant scope, a failed payment walking the dunning schedule on a fake clock to suspension
/// (enforced by the tenant lifecycle middleware), and reactivation on payment.
/// </summary>
public sealed class PaymentIntegrationTests
{
    [IntegrationFact]
    public async Task Checkout_webhooks_dunning_suspension_and_reactivation_through_the_api()
    {
        var clock = new MovableClock(DateTimeOffset.UtcNow);
        await using var baseFactory = new MurimiApiFactory();
        await using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock)));
        Guid tenantId = Guid.NewGuid();
        Guid marker = Guid.NewGuid();
        using HttpClient client = TenantClient(factory, tenantId);
        using HttpClient anonymous = factory.CreateClient();
        DateTimeOffset start = clock.Now;

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/saas/account", new
        {
            legalName = "Payments Integration Farm", displayName = "Payments Farm", slug = $"payments-{marker:N}",
            countryCode = "ZA", billingCurrency = "USD", timeZone = "Africa/Johannesburg"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/saas/account/activate", new { reason = "" })).StatusCode);
        HttpResponseMessage planCreated = await client.PostAsJsonAsync("/api/v1/saas/plans", new
        {
            code = $"producer-{marker:N}", name = "Producer", planVersion = 1, billingInterval = 1, basePrice = 25, currency = "USD",
            effectiveFrom = start.AddMinutes(-5)
        });
        Guid planId = (await Json(planCreated)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/saas/plans/{planId}/entitlements", new
        {
            key = "api-requests", kind = 2, includedAmount = 1000, unit = "requests", enforcement = 3
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/saas/plans/{planId}/publish", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await client.GetAsync("/api/v1/platform")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/saas/billing/checkout", new { planVersionId = planId })).StatusCode);
        HttpResponseMessage checkout = await client.PostAsJsonAsync("/api/v1/saas/billing/checkout", new { planVersionId = planId, billingEmail = "Billing@Example.test" });
        Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
        JsonElement session = await Json(checkout);
        Assert.Equal("fake", session.GetProperty("provider").GetString());
        Assert.StartsWith(FakePaymentProvider.HostedBase.ToString(), session.GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/saas/billing/portal", null)).StatusCode);

        var fake = factory.Services.GetRequiredService<FakePaymentProvider>();
        string customer = $"fake_cus_{tenantId:N}";
        string subscriptionReference = $"fake_sub_{marker:N}";
        string invoiceReference = $"fake_in_{marker:N}";
        var subscription = new PaymentSubscriptionSnapshot(subscriptionReference, customer, PaymentSubscriptionState.Active, start.AddMinutes(-1),
            start.AddDays(30), null, null, null, null, planId);

        // Signed delivery is stored once; a redelivery is acknowledged as a duplicate; a bad signature is refused and logged.
        var created = new PaymentProviderEvent("fake", $"evt_created_{marker:N}", PaymentEventType.SubscriptionUpdated, "subscription.created", start, customer, Subscription: subscription);
        Assert.True((await DeliverAsync(anonymous, fake, created)).GetProperty("matched").GetBoolean());
        Assert.True((await DeliverAsync(anonymous, fake, created)).GetProperty("duplicate").GetBoolean());
        (string body, _) = fake.CreateWebhook(created with { EventId = $"evt_forged_{marker:N}" });
        using (var forged = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/fake") { Content = new StringContent(body, Encoding.UTF8, "application/json") })
        {
            forged.Headers.Add(FakePaymentProvider.SignatureHeader, "sha256=00");
            Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.SendAsync(forged)).StatusCode);
        }
        HttpResponseMessage unknownProvider = await anonymous.PostAsync("/api/v1/payments/webhooks/stripe", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.True(unknownProvider.StatusCode == HttpStatusCode.NotFound, await unknownProvider.Content.ReadAsStringAsync());
        Assert.True(await RejectedWebhookLoggedAsync(factory, start));

        Assert.Equal(1, await ProcessPendingAsync(factory, tenantId));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform")).StatusCode);

        var invoice = new PaymentInvoiceSnapshot(invoiceReference, customer, subscriptionReference, $"F-{marker:N}"[..20], PaymentInvoiceState.Open,
            28.75m, 3.75m, 28.75m, "USD", start, null, null);
        await DeliverAsync(anonymous, fake, new PaymentProviderEvent("fake", $"evt_failed_{marker:N}", PaymentEventType.PaymentFailed, "invoice.payment_failed",
            start, customer, invoice));
        Assert.Equal(1, await ProcessPendingAsync(factory, tenantId));
        // Past due is the grace period: access continues.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform")).StatusCode);

        int reminders = 0;
        foreach (int day in new[] { 0, 3, 7 })
        {
            clock.Now = start.AddDays(day).AddMinutes(1);
            reminders += (await RunDunningAsync(factory, tenantId)).RemindersSent;
        }
        Assert.Equal(3, reminders);
        clock.Now = start.AddDays(14).AddMinutes(1);
        Assert.Equal(1, (await RunDunningAsync(factory, tenantId)).Suspended);
        Assert.Equal(HttpStatusCode.PaymentRequired, (await client.GetAsync("/api/v1/platform")).StatusCode);

        await DeliverAsync(anonymous, fake, new PaymentProviderEvent("fake", $"evt_paid_{marker:N}", PaymentEventType.PaymentSucceeded, "invoice.paid",
            clock.Now, customer, invoice with { State = PaymentInvoiceState.Paid, AmountDue = 0, PaidAt = clock.Now }));
        Assert.Equal(1, await ProcessPendingAsync(factory, tenantId));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform")).StatusCode);

        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantId);
        await using var steps = new NpgsqlCommand("select string_agg(kind::text, ',' order by occurred_at, kind) from saas.dunning_steps", connection);
        Assert.Equal("1,3,3,3,4", (string?)await steps.ExecuteScalarAsync());
        await using var invoices = new NpgsqlCommand("select status, tax, total from saas.invoices", connection);
        await using (NpgsqlDataReader reader = await invoices.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal((3, 3.75m, 28.75m), (reader.GetInt32(0), reader.GetDecimal(1), reader.GetDecimal(2)));
        }
    }

    [IntegrationFact]
    public async Task Payment_tables_are_forced_rls_history_is_append_only_and_event_ids_are_global()
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await using (var policy = new NpgsqlCommand("""
            select bool_and(c.relrowsecurity and c.relforcerowsecurity), count(*)
            from pg_class c join pg_namespace n on n.oid=c.relnamespace
            where n.nspname='saas' and c.relname in ('payment_webhook_events','dunning_cases','dunning_steps','billing_reconciliation_runs','billing_discrepancies')
            """, connection))
        await using (NpgsqlDataReader reader = await policy.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.True(reader.GetBoolean(0));
            Assert.Equal(5L, reader.GetInt64(1));
        }

        Guid tenantA = Guid.NewGuid(), tenantB = Guid.NewGuid();
        string eventId = $"evt_{Guid.NewGuid():N}";
        await SetTenantAsync(connection, tenantA);
        await InsertEventAsync(connection, tenantA, eventId);
        await SetTenantAsync(connection, tenantB);
        await using (var hidden = new NpgsqlCommand("select count(*) from saas.payment_webhook_events where provider_event_id=@id", connection))
        {
            hidden.Parameters.AddWithValue("id", eventId);
            Assert.Equal(0L, (long)(await hidden.ExecuteScalarAsync())!);
        }
        await using (var exists = new NpgsqlCommand("select saas.payment_event_exists('fake', @id)", connection))
        {
            exists.Parameters.AddWithValue("id", eventId);
            Assert.True((bool)(await exists.ExecuteScalarAsync())!);
        }
        PostgresException duplicate = await Assert.ThrowsAsync<PostgresException>(() => InsertEventAsync(connection, tenantB, eventId));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);

        // Billing account, invoice, dunning case and step for tenant A; the step cannot be changed afterwards.
        await SetTenantAsync(connection, tenantA);
        Guid accountId = Guid.NewGuid(), invoiceId = Guid.NewGuid(), caseId = Guid.NewGuid(), stepId = Guid.NewGuid();
        string customer = $"fake_cus_{Guid.NewGuid():N}";
        await using (var seed = new NpgsqlCommand("""
            insert into saas.billing_accounts(id,provider,provider_customer_reference,billing_email,status,created_at,tenant_id,created_at_utc,updated_at_utc,version)
              values(@account,'fake',@customer,'a@example.test',1,now(),@tenant,now(),now(),1);
            insert into saas.invoices(id,billing_account_id,invoice_number,subtotal,tax,total,currency,status,issued_at,due_at,tenant_id,created_at_utc,updated_at_utc,version)
              values(@invoice,@account,@number,10,0,10,'USD',2,now(),now(),@tenant,now(),now(),1);
            insert into saas.dunning_cases(id,invoice_id,billing_account_id,status,opened_at,grace_ends_at,reminder_offset_hours,reminders_sent,failed_attempts,next_action_at,tenant_id,created_at_utc,updated_at_utc,version)
              values(@case,@invoice,@account,1,now(),now()+interval '14 days','{0,72}',0,1,now(),@tenant,now(),now(),1);
            insert into saas.dunning_steps(id,case_id,kind,occurred_at,detail,tenant_id,created_at_utc,updated_at_utc,version)
              values(@step,@case,1,now(),'Opened.',@tenant,now(),now(),1);
            """, connection))
        {
            seed.Parameters.AddWithValue("account", accountId); seed.Parameters.AddWithValue("invoice", invoiceId);
            seed.Parameters.AddWithValue("case", caseId); seed.Parameters.AddWithValue("step", stepId);
            seed.Parameters.AddWithValue("customer", customer); seed.Parameters.AddWithValue("number", $"N-{Guid.NewGuid():N}");
            seed.Parameters.AddWithValue("tenant", tenantA);
            await seed.ExecuteNonQueryAsync();
        }
        await using (var mutate = new NpgsqlCommand("update saas.dunning_steps set detail='changed' where id=@id", connection))
        {
            mutate.Parameters.AddWithValue("id", stepId);
            await Assert.ThrowsAsync<PostgresException>(() => mutate.ExecuteNonQueryAsync());
        }

        // The tenant lookups work without a tenant setting and return only ids.
        await SetTenantAsync(connection, Guid.NewGuid());
        await using (var resolve = new NpgsqlCommand("select saas.resolve_payment_tenant('fake', @customer, null)", connection))
        {
            resolve.Parameters.AddWithValue("customer", customer);
            Assert.Equal(tenantA, (Guid)(await resolve.ExecuteScalarAsync())!);
        }
        await using (var due = new NpgsqlCommand("select count(*) from saas.due_dunning_tenants(now() + interval '1 minute') where tenant_id=@tenant", connection))
        {
            due.Parameters.AddWithValue("tenant", tenantA);
            Assert.Equal(1L, (long)(await due.ExecuteScalarAsync())!);
        }
        await using (var billed = new NpgsqlCommand("select count(*) from saas.payment_provider_tenants('fake') where tenant_id=@tenant", connection))
        {
            billed.Parameters.AddWithValue("tenant", tenantA);
            Assert.Equal(1L, (long)(await billed.ExecuteScalarAsync())!);
        }
    }

    private static async Task<JsonElement> DeliverAsync(HttpClient client, FakePaymentProvider fake, PaymentProviderEvent paymentEvent)
    {
        (string body, string signature) = fake.CreateWebhook(paymentEvent);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhooks/fake") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add(FakePaymentProvider.SignatureHeader, signature);
        HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    /// <summary>What the Worker's outbox handler does, for every received event of the tenant.</summary>
    private static async Task<int> ProcessPendingAsync(WebApplicationFactory<Program> factory, Guid tenantId)
    {
        Guid[] pending;
        using (IServiceScope scope = TenantScope(factory, tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<IPlatformDbContext>();
            using IDisposable control = scope.ServiceProvider.GetRequiredService<TenantDatabaseRoutingScope>().EnterControlPlane();
            pending = await db.PaymentWebhookEvents.Where(x => x.Status == PaymentWebhookEventStatus.Received).Select(x => x.Id).ToArrayAsync();
            string[] queued = (await db.OutboxMessages.Where(x => x.Type == PaymentOutbox.WebhookEventReceived && x.ProcessedAt == null)
                .Select(x => x.Payload).ToArrayAsync());
            Assert.All(pending, id => Assert.Contains(queued, payload => payload.Contains(id.ToString())));
        }
        foreach (Guid id in pending)
        {
            using IServiceScope scope = TenantScope(factory, tenantId);
            ProcessWebhookEventResult result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ProcessWebhookEventCommand(id));
            Assert.Equal(ProcessWebhookEventOutcome.Applied, result.Outcome);
        }
        return pending.Length;
    }

    private static async Task<RunDunningResult> RunDunningAsync(WebApplicationFactory<Program> factory, Guid tenantId)
    {
        using IServiceScope scope = TenantScope(factory, tenantId);
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunDunningCommand());
    }

    private static async Task<bool> RejectedWebhookLoggedAsync(WebApplicationFactory<Program> factory, DateTimeOffset since)
    {
        using IServiceScope scope = TenantScope(factory, AccountTenant.Id);
        var db = scope.ServiceProvider.GetRequiredService<IPlatformDbContext>();
        using IDisposable control = scope.ServiceProvider.GetRequiredService<TenantDatabaseRoutingScope>().EnterControlPlane();
        return await db.SecurityEvents.AnyAsync(x => x.EventType == "PaymentWebhookRejected" && x.OccurredAt >= since.AddMinutes(-1));
    }

    private static IServiceScope TenantScope(WebApplicationFactory<Program> factory, Guid tenantId)
    {
        IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Resolve(tenantId);
        return scope;
    }

    private static HttpClient TenantClient(WebApplicationFactory<Program> factory, Guid tenantId)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenantId.ToString());
        client.DefaultRequestHeaders.Add("X-Development-Subject", "integration-bootstrap");
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
        => (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync())).RootElement.Clone();

    private static async Task InsertEventAsync(NpgsqlConnection connection, Guid tenantId, string eventId)
    {
        await using var insert = new NpgsqlCommand("""
            insert into saas.payment_webhook_events(id,provider,provider_event_id,event_type,provider_event_type,occurred_at,received_at,payload_json,status,tenant_id,created_at_utc,updated_at_utc,version)
            values(@id,'fake',@event,2,'invoice.payment_failed',now(),now(),'{}',1,@tenant,now(),now(),1)
            """, connection);
        insert.Parameters.AddWithValue("id", Guid.NewGuid()); insert.Parameters.AddWithValue("event", eventId); insert.Parameters.AddWithValue("tenant", tenantId);
        await insert.ExecuteNonQueryAsync();
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, Guid tenantId)
    {
        await using var command = new NpgsqlCommand("select set_config('app.tenant_id',@tenant,false)", connection);
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private sealed class MovableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
