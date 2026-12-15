using System.Collections.Concurrent;
using System.Net;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging;
using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;

public sealed class WorkerDatabaseRoutingIntegrationTests
{
    private const string DedicatedKey = "tenant-dedicated";
    private const string EventType = "Harvest.Recorded";
    private static readonly string SigningKeyHash = new('a', 64);

    [MultiDatabaseIntegrationFact]
    public async Task Outbox_and_webhook_workers_claim_and_complete_rows_in_a_dedicated_database()
    {
        string control = MurimiApiFactory.ConnectionString;
        string dedicated = Environment.GetEnvironmentVariable("MURIMIOS_TEST_SECOND_CONNECTION")!;
        Assert.NotEqual(new NpgsqlConnectionStringBuilder(control).Database, new NpgsqlConnectionStringBuilder(dedicated).Database);

        Guid tenantId = Guid.NewGuid();
        Guid subscriptionId = Guid.NewGuid();
        Guid outboxId = Guid.NewGuid();
        await SeedDedicatedTenantAsync(dedicated, tenantId, subscriptionId, outboxId);

        var options = new TenantDatabaseOptions { ControlDatabaseKey = "primary" };
        options.Connections[DedicatedKey] = dedicated;
        var registry = new TenantDatabaseRegistry(Options.Create(options), new ConfigurationBuilder().Build(), control);
        await using var outboxStores = new TenantDatabaseStores<IOutboxStore>(registry, connection => new PostgresOutboxStore(connection));
        await using var webhookStores = new TenantDatabaseStores<IWebhookStore>(registry, connection => new PostgresWebhookStore(connection));
        Assert.Equal(["primary", DedicatedKey], outboxStores.DatabaseKeys);

        var publisher = new RecordingPublisher();
        var outbox = new OutboxDispatcher(outboxStores.GetControlStore(), publisher, new OutboxDispatcherOptions(),
            TimeProvider.System, NullLogger<OutboxDispatcher>.Instance);
        var receiver = new RecordingWebhookReceiver();
        using var http = new HttpClient(receiver);
        var webhooks = new WebhookDispatcher(webhookStores.GetControlStore(), http, new WebhookDispatcherOptions(),
            TimeProvider.System, NullLogger<WebhookDispatcher>.Instance);
        Guid workerId = Guid.NewGuid();

        // Drain until this tenant's rows are done; the control database may hold rows from other tests.
        for (int cycle = 0; cycle < 20 && !(publisher.Published.ContainsKey(outboxId) && !receiver.Deliveries.IsEmpty); cycle++)
        {
            TenantDatabaseCycleResult published = await outboxStores.ForEachDatabaseAsync("outbox",
                (_, store, ct) => outbox.DispatchBatchAsync(store, workerId, ct), TimeSpan.FromSeconds(1), NullLogger.Instance, default);
            TenantDatabaseCycleResult delivered = await webhookStores.ForEachDatabaseAsync("webhook",
                (_, store, ct) => webhooks.DispatchBatchAsync(store, workerId, ct), TimeSpan.FromSeconds(1), NullLogger.Instance, default);
            Assert.Empty(published.FailedDatabaseKeys);
            Assert.Empty(delivered.FailedDatabaseKeys);
        }

        Assert.Equal(tenantId, publisher.Published[outboxId]);
        Assert.Single(receiver.Deliveries);

        await using var connection = new NpgsqlConnection(dedicated);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantId);
        await using (var outboxState = new NpgsqlCommand(
            "select processed_at is not null and lock_id is null from messaging.outbox_messages where id=@id", connection))
        {
            outboxState.Parameters.AddWithValue("id", outboxId);
            Assert.Equal(true, await outboxState.ExecuteScalarAsync());
        }
        await using (var deliveryState = new NpgsqlCommand(
            "select status, attempts from external_api.webhook_deliveries where outbox_message_id=@id and subscription_id=@subscription", connection))
        {
            deliveryState.Parameters.AddWithValue("id", outboxId);
            deliveryState.Parameters.AddWithValue("subscription", subscriptionId);
            await using NpgsqlDataReader reader = await deliveryState.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(4, reader.GetInt32(0)); // WebhookDeliveryStatus.Delivered
            Assert.Equal(1, reader.GetInt32(1));
        }

        await using var controlConnection = new NpgsqlConnection(control);
        await controlConnection.OpenAsync();
        await SetTenantAsync(controlConnection, tenantId);
        await using var leaked = new NpgsqlCommand("select count(*) from messaging.outbox_messages where id=@id", controlConnection);
        leaked.Parameters.AddWithValue("id", outboxId);
        Assert.Equal(0L, await leaked.ExecuteScalarAsync());
    }

    private static async Task SeedDedicatedTenantAsync(string dedicated, Guid tenantId, Guid subscriptionId, Guid outboxId)
    {
        await using var connection = new NpgsqlConnection(dedicated);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using (var subscription = new NpgsqlCommand("""
            insert into external_api.webhook_subscriptions(
                id,name,endpoint,event_types,signing_key_hash,secret_version,maximum_attempts,status,registered_at,
                created_by,tenant_id,created_at_utc,updated_at_utc,version)
            values(@id,'dedicated routing','https://dedicated.example.test/hook',@types,@hash,1,3,1,@now,
                'integration-test',@tenant,@now,@now,1)
            """, connection))
        {
            subscription.Parameters.AddWithValue("id", subscriptionId);
            subscription.Parameters.AddWithValue("types", new[] { EventType });
            subscription.Parameters.AddWithValue("hash", SigningKeyHash);
            subscription.Parameters.AddWithValue("now", now);
            subscription.Parameters.AddWithValue("tenant", tenantId);
            Assert.Equal(1, await subscription.ExecuteNonQueryAsync());
        }
        // The outbox insert trigger fans the event out to the subscription as a pending webhook delivery.
        await using var outbox = new NpgsqlCommand("""
            insert into messaging.outbox_messages(
                id,tenant_id,type,payload,occurred_at,processed_at,available_at,lock_id,locked_until,
                dead_lettered_at,attempts,last_error)
            values(@id,@tenant,@type,cast(@payload as jsonb),@now,null,@now,null,null,null,0,null)
            """, connection);
        outbox.Parameters.AddWithValue("id", outboxId);
        outbox.Parameters.AddWithValue("tenant", tenantId);
        outbox.Parameters.AddWithValue("type", EventType);
        outbox.Parameters.AddWithValue("payload", "{\"lot\":\"dedicated\"}");
        outbox.Parameters.AddWithValue("now", now);
        Assert.Equal(1, await outbox.ExecuteNonQueryAsync());
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, Guid tenantId)
    {
        await using var tenant = new NpgsqlCommand("select set_config('app.tenant_id',@tenant,false)", connection);
        tenant.Parameters.AddWithValue("tenant", tenantId.ToString());
        await tenant.ExecuteNonQueryAsync();
    }

    private sealed class RecordingPublisher : IIntegrationEventPublisher
    {
        public ConcurrentDictionary<Guid, Guid> Published { get; } = new();

        public Task PublishAsync(OutboxEnvelope message, CancellationToken cancellationToken)
        {
            Published[message.Id] = message.TenantId;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingWebhookReceiver : HttpMessageHandler
    {
        public ConcurrentBag<Guid> Deliveries { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host == "dedicated.example.test")
            {
                string body = await request.Content!.ReadAsStringAsync(cancellationToken);
                Assert.Contains("dedicated", body);
                Deliveries.Add(Guid.Parse(request.Headers.GetValues("X-MurimiOS-Delivery").Single()));
            }
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
