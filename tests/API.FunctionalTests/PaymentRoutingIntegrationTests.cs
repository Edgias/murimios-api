using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.ProcessWebhookEvent;
using EdgIQ.MurimiOS.Infrastructure.Payments.FakeMobileMoney;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using PaymentWebhookEventStatus = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEventStatus;

/// <summary>
/// Task 28 on PostgreSQL: a tenant in a country with no payment provider is refused checkout, an operator gives
/// it the fake mobile money provider, and it pays by approval through the per-provider webhook route; routing
/// management through the API; and the database rules for the new tables.
/// </summary>
public sealed class PaymentRoutingIntegrationTests
{
    [IntegrationFact]
    public async Task Tenant_without_a_provider_is_refused_then_pays_by_approval_after_an_operator_assigns_one()
    {
        var clock = new MovableClock(DateTimeOffset.UtcNow);
        await using var baseFactory = new MurimiApiFactory();
        await using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock)));
        Guid tenantId = Guid.NewGuid();
        Guid marker = Guid.NewGuid();
        using HttpClient client = TenantClient(factory, tenantId);
        using HttpClient anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/saas/account", new
        {
            legalName = "Mobile Money Farm", displayName = "Mobile Money Farm", slug = $"mobile-money-{marker:N}",
            countryCode = "ZW", billingCurrency = "USD", timeZone = "Africa/Harare"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/saas/account/activate", new { reason = "" })).StatusCode);
        Guid planId = (await Json(await client.PostAsJsonAsync("/api/v1/saas/plans", new
        {
            code = $"grower-{marker:N}", name = "Grower", planVersion = 1, billingInterval = 1, basePrice = 12, currency = "USD",
            effectiveFrom = clock.Now.AddMinutes(-5)
        }))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/saas/plans/{planId}/entitlements", new
        {
            key = "api-requests", kind = 2, includedAmount = 1000, unit = "requests", enforcement = 3
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/saas/plans/{planId}/publish", new { })).StatusCode);

        // Zimbabwe is seeded with no payment provider: a clear refusal, and routing says so.
        HttpResponseMessage refused = await client.PostAsJsonAsync("/api/v1/saas/billing/checkout", new { planVersionId = planId, billingEmail = "billing@example.test" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("no_payment_provider_for_country", (await Json(refused)).GetProperty("code").GetString());
        JsonElement before = await Json(await client.GetAsync("/api/v1/saas/billing/provider"));
        Assert.Equal(JsonValueKind.Null, before.GetProperty("routed").GetProperty("provider").ValueKind);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/v1/saas/billing/provider", new { provider = "stripe", reason = "Not registered here." })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/v1/saas/billing/provider", new { provider = "fake-mobile-money", reason = "Pilot tenant." })).StatusCode);

        HttpResponseMessage checkout = await client.PostAsJsonAsync("/api/v1/saas/billing/checkout", new { planVersionId = planId, billingEmail = "billing@example.test" });
        Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
        JsonElement session = await Json(checkout);
        Assert.Equal("fake-mobile-money", session.GetProperty("provider").GetString());
        string reference = session.GetProperty("sessionReference").GetString()!;
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/v1/saas/billing/portal", null)).StatusCode);

        var mobile = factory.Services.GetRequiredService<FakeMobileMoneyProvider>();
        FakeMobileMoneyCallback callback = mobile.Approve(reference)!;
        Assert.True((await DeliverAsync(anonymous, "fake-mobile-money", callback)).GetProperty("matched").GetBoolean());
        Assert.True((await DeliverAsync(anonymous, "fake-mobile-money", callback)).GetProperty("duplicate").GetBoolean());
        HttpResponseMessage unknown = await anonymous.PostAsync("/api/v1/payments/webhooks/no-such-provider", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(1, await ProcessPendingAsync(factory, tenantId));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/platform")).StatusCode);

        // A later callback for the same request is stored but changes nothing.
        await DeliverAsync(anonymous, "fake-mobile-money", mobile.Callback(reference));
        Assert.Equal(0, await ProcessPendingAsync(factory, tenantId, expectApplied: false));

        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantId);
        await using (var check = new NpgsqlCommand("""
            select s.status, s.managed_renewal_provider, i.status, i.charged_amount, i.settled_amount, r.status,
                   (select count(*) from saas.tenant_payment_providers)
            from saas.subscriptions s join saas.invoices i on i.subscription_id = s.id join saas.payment_requests r on r.invoice_id = i.id
            """, connection))
        await using (NpgsqlDataReader reader = await check.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal((2, "fake-mobile-money", 3, 12m, 11.82m, 2, 1L),
                (reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), reader.GetDecimal(3), reader.GetDecimal(4), reader.GetInt32(5), reader.GetInt64(6)));
        }
    }

    [IntegrationFact]
    public async Task Operators_manage_routes_through_the_api_with_history()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient client = TenantClient(factory, Guid.NewGuid());
        JsonElement listed = await Json(await client.GetAsync("/api/v1/saas/payments/routes"));
        Assert.Contains(listed.GetProperty("providers").EnumerateArray(), x => x.GetProperty("key").GetString() == "fake-mobile-money"
            && !x.GetProperty("automaticRecurring").GetBoolean() && x.GetProperty("paymentRequests").GetBoolean());
        foreach (string country in new[] { "ZW", "BW", "ZM", "TZ", "UG", "KE" })
            Assert.Contains(listed.GetProperty("routes").EnumerateArray(), x => x.GetProperty("countryCode").GetString() == country
                && x.GetProperty("provider").ValueKind == JsonValueKind.Null);
        // Owner decision: South Africa uses the platform default (Stripe in production), so its seeded route is retired.
        Assert.DoesNotContain(listed.GetProperty("routes").EnumerateArray(), x => x.GetProperty("countryCode").GetString() == "ZA");

        // Antarctica: no tenant there, so this cannot disturb other tests sharing the database.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/v1/saas/payments/routes", new { countryCode = "AQ", provider = "fake-mobile-money", reason = "Not declared." })).StatusCode);
        HttpResponseMessage set = await client.PutAsJsonAsync("/api/v1/saas/payments/routes", new { countryCode = "AQ", currency = "USD", provider = "fake", reason = "Research stations." });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Guid routeId = (await Json(set)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/saas/payments/routes/retire", new { countryCode = "AQ", currency = "USD", reason = "Done." })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/v1/saas/payments/routes/retire", new { countryCode = "AQ", currency = "USD", reason = "Again." })).StatusCode);
        JsonElement history = await Json(await client.GetAsync("/api/v1/saas/payments/routes?includeRetired=true"));
        JsonElement retired = history.GetProperty("routes").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == routeId);
        Assert.Equal("Done.", retired.GetProperty("retiredReason").GetString());
    }

    [IntegrationFact]
    public async Task Routing_tables_keep_history_isolate_tenants_and_expose_only_tenant_ids()
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await using (var policy = new NpgsqlCommand("""
            select bool_and(c.relrowsecurity and c.relforcerowsecurity), count(*)
            from pg_class c join pg_namespace n on n.oid=c.relnamespace
            where n.nspname='saas' and c.relname in ('tenant_payment_providers','payment_requests')
            """, connection))
        await using (NpgsqlDataReader reader = await policy.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal((true, 2L), (reader.GetBoolean(0), reader.GetInt64(1)));
        }

        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        Guid routeId = Guid.NewGuid();
        await Exec(connection, "insert into saas.payment_routes(id,country_code,currency,provider,reason,created_at,created_by) values(@id,'AQ','NZD','fake','x',now(),'test')", ("id", routeId));
        await Exec(connection, "savepoint s1");
        await Assert.ThrowsAsync<PostgresException>(() => Exec(connection, "update saas.payment_routes set provider='stripe' where id=@id", ("id", routeId)));
        await Exec(connection, "rollback to savepoint s1");
        await Assert.ThrowsAsync<PostgresException>(() => Exec(connection, "delete from saas.payment_routes where id=@id", ("id", routeId)));
        await Exec(connection, "rollback to savepoint s1");
        PostgresException twoActive = await Assert.ThrowsAsync<PostgresException>(() => Exec(connection,
            "insert into saas.payment_routes(id,country_code,currency,provider,reason,created_at,created_by) values(gen_random_uuid(),'AQ','NZD',null,'x',now(),'test')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, twoActive.SqlState);
        await Exec(connection, "rollback to savepoint s1");
        await Exec(connection, "update saas.payment_routes set retired_at=now(), retired_by='test', retired_reason='done' where id=@id", ("id", routeId));

        Guid tenantA = Guid.NewGuid(), tenantB = Guid.NewGuid(), first = Guid.NewGuid();
        await SetTenantAsync(connection, tenantA);
        const string assign = "insert into saas.tenant_payment_providers(id,provider,source,reason,assigned_at,assigned_by,tenant_id,created_at_utc,updated_at_utc,version) values(@id,'fake',1,'x',now(),'test',@tenant,now(),now(),1)";
        await Exec(connection, assign, ("id", first), ("tenant", tenantA));
        await Exec(connection, "savepoint s2");
        PostgresException twoCurrent = await Assert.ThrowsAsync<PostgresException>(() => Exec(connection, assign, ("id", Guid.NewGuid()), ("tenant", tenantA)));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, twoCurrent.SqlState);
        await Exec(connection, "rollback to savepoint s2");
        await Assert.ThrowsAsync<PostgresException>(() => Exec(connection, "update saas.tenant_payment_providers set provider='stripe' where id=@id", ("id", first)));
        await Exec(connection, "rollback to savepoint s2");
        await Exec(connection, "update saas.tenant_payment_providers set ended_at=now(), ended_by='op' where id=@id", ("id", first));
        await SetTenantAsync(connection, tenantB);
        await using (var hidden = new NpgsqlCommand("select count(*) from saas.tenant_payment_providers where id=@id", connection))
        {
            hidden.Parameters.AddWithValue("id", first);
            Assert.Equal(0L, (long)(await hidden.ExecuteScalarAsync())!);
        }
        await using (var due = new NpgsqlCommand("select count(*) from saas.due_payment_request_tenants(now()) where tenant_id=@t", connection))
        {
            due.Parameters.AddWithValue("t", tenantA);
            Assert.Equal(0L, (long)(await due.ExecuteScalarAsync())!);
        }
        await transaction.RollbackAsync();
    }

    private static async Task Exec(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<JsonElement> DeliverAsync(HttpClient client, string provider, FakeMobileMoneyCallback callback)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/webhooks/{provider}") { Content = new StringContent(callback.Body, Encoding.UTF8, "application/json") };
        request.Headers.Add(FakeMobileMoneyProvider.SignatureHeader, callback.Signature);
        HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static async Task<int> ProcessPendingAsync(WebApplicationFactory<Program> factory, Guid tenantId, bool expectApplied = true)
    {
        Guid[] pending;
        using (IServiceScope scope = TenantScope(factory, tenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<IPlatformDbContext>();
            using IDisposable control = scope.ServiceProvider.GetRequiredService<TenantDatabaseRoutingScope>().EnterControlPlane();
            pending = await db.PaymentWebhookEvents.Where(x => x.Status == PaymentWebhookEventStatus.Received).Select(x => x.Id).ToArrayAsync();
        }
        int applied = 0;
        foreach (Guid id in pending)
        {
            using IServiceScope scope = TenantScope(factory, tenantId);
            ProcessWebhookEventResult result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ProcessWebhookEventCommand(id));
            Assert.Equal(expectApplied ? ProcessWebhookEventOutcome.Applied : ProcessWebhookEventOutcome.Ignored, result.Outcome);
            if (result.Outcome == ProcessWebhookEventOutcome.Applied) applied++;
        }
        return applied;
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
