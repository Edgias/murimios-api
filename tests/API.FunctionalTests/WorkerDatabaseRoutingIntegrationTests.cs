using System.Collections.Concurrent;
using System.Net;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Analytics;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging;
using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using EdgIQ.MurimiOS.Infrastructure.Integrations;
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

    [MultiDatabaseIntegrationFact]
    public async Task Ingestion_mqtt_analytics_and_lifecycle_stores_process_a_placed_tenant_in_the_dedicated_database()
    {
        string control = MurimiApiFactory.ConnectionString;
        string dedicated = Environment.GetEnvironmentVariable("MURIMIOS_TEST_SECOND_CONNECTION")!;
        TenantDatabaseRegistry registry = Registry(control, dedicated);
        var tenant = new SeededTenant(Guid.NewGuid());
        await SeedIntegrationTenantAsync(dedicated, tenant);
        await PlaceTenantAsync(control, tenant.TenantId, DedicatedKey);

        TenantPlacementSnapshot snapshot = await new PostgresTenantPlacementDirectory(registry).LoadAsync(default);
        WorkerTenantScope dedicatedScope = snapshot.ScopeFor(DedicatedKey);
        Assert.True(dedicatedScope.Allows(tenant.TenantId));
        Assert.False(snapshot.ScopeFor("primary").Allows(tenant.TenantId));
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // Provider ingestion: the due feed is scheduled and claimed in the dedicated database.
        await using var ingestionStores = new TenantDatabaseStores<IScheduledIngestionStore>(registry,
            connection => new PostgresScheduledIngestionStore(connection));
        IScheduledIngestionStore ingestion = ingestionStores.Get(DedicatedKey);
        Assert.True(await ingestion.ScheduleDueAsync(now, 1000, 3, dedicatedScope, default) >= 1);
        ClaimedIngestionJob? job = await DrainUntilAsync(
            () => ingestion.ClaimAsync(Guid.NewGuid(), now, 60, dedicatedScope, default), x => x.TenantId == tenant.TenantId);
        Assert.NotNull(job);

        // MQTT: the subscription is discovered in the dedicated database and in no other.
        await using var mqttStores = new TenantDatabaseStores<IMqttSubscriptionStore>(registry,
            connection => new PostgresMqttSubscriptionStore(connection));
        var discovered = new ConcurrentDictionary<string, MqttSubscriptionDescriptor[]>();
        TenantDatabaseCycleResult mqtt = await mqttStores.ForEachDatabaseAsync("mqtt_discovery", async (key, store, ct) =>
        {
            WorkerTenantScope scope = snapshot.ScopeFor(key);
            discovered[key] = [.. (await store.ListActiveAsync(ct)).Where(x => scope.Allows(x.TenantId) && x.TenantId == tenant.TenantId)];
            return discovered[key].Length;
        }, TimeSpan.Zero, NullLogger.Instance, default);
        Assert.Empty(mqtt.FailedDatabaseKeys);
        Assert.Empty(discovered["primary"]);
        MqttSubscriptionDescriptor subscription = Assert.Single(discovered[DedicatedKey]);
        Assert.Equal((tenant.FeedId, tenant.ConnectionId, tenant.CredentialId),
            (subscription.FeedId, subscription.ConnectionId, subscription.CredentialId));

        // Analytics maintenance: the due schedule becomes a projection run claimed in the dedicated database.
        var analytics = new PostgresAnalyticsMaintenanceStore(dedicated);
        Assert.True(await analytics.ScheduleDueAsync(now, 1000, dedicatedScope, default) >= 1);
        ClaimedAnalyticsProjection? projection = await DrainUntilAsync(
            () => analytics.ClaimAsync(Guid.NewGuid(), now, 60, 3, dedicatedScope, default), x => x.TenantId == tenant.TenantId);
        Assert.NotNull(projection);
        await analytics.FailAsync(projection.RunId, projection.LeaseId, now, 1, "routing test", default);

        // Connected-data lifecycle: partition maintenance runs in every database, the dedicated one included.
        await using var lifecycleStores = new TenantDatabaseStores<IConnectedDataLifecycleStore>(registry,
            connection => new PostgresConnectedDataLifecycleStore(connection));
        var partitionResults = new ConcurrentDictionary<string, int>();
        TenantDatabaseCycleResult lifecycle = await lifecycleStores.ForEachDatabaseAsync("connected_data_lifecycle",
            async (key, store, ct) => partitionResults[key] = await store.EnsureFuturePartitionsAsync(now, 3, ct),
            TimeSpan.Zero, NullLogger.Instance, default);
        Assert.Empty(lifecycle.FailedDatabaseKeys);
        Assert.Equal(["primary", DedicatedKey], partitionResults.Keys.Order(StringComparer.Ordinal));
        Assert.All(partitionResults.Values, result => Assert.True(result >= 0));
        await using var connection = new NpgsqlConnection(dedicated);
        await connection.OpenAsync();
        await using var partition = new NpgsqlCommand("select to_regclass(@name) is not null", connection);
        partition.Parameters.AddWithValue("name", $"connected.sensor_readings_{now.UtcDateTime.Year + 3}");
        Assert.Equal(true, await partition.ExecuteScalarAsync());
    }

    [MultiDatabaseIntegrationFact]
    public async Task Rows_left_in_the_source_database_after_cutover_are_not_processed()
    {
        string control = MurimiApiFactory.ConnectionString;
        string dedicated = Environment.GetEnvironmentVariable("MURIMIOS_TEST_SECOND_CONNECTION")!;
        TenantDatabaseRegistry registry = Registry(control, dedicated);
        // The tenant moved from the control database to the dedicated one; the control copy is kept for rollback.
        var tenant = new SeededTenant(Guid.NewGuid());
        await SeedIntegrationTenantAsync(control, tenant);
        await SeedIntegrationTenantAsync(dedicated, tenant);
        await PlaceTenantAsync(control, tenant.TenantId, DedicatedKey);
        TenantPlacementSnapshot snapshot = await new PostgresTenantPlacementDirectory(registry).LoadAsync(default);
        WorkerTenantScope controlScope = snapshot.ScopeFor("primary");
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // Source (control) database: run the scoped functions inside a transaction that is rolled back,
        // so other tests' rows in the shared control database are left untouched.
        await using (var connection = new NpgsqlConnection(control))
        {
            await connection.OpenAsync();
            await SetTenantAsync(connection, tenant.TenantId);
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
            await ScalarAsync(connection, "select integrations.schedule_due_jobs(@now,1000,3,@only_tenants,@except_tenants)", controlScope, now);
            await ScalarAsync(connection, "select analytics.schedule_due_projections(@now,1000,@only_tenants,@except_tenants)", controlScope, now);
            Assert.Equal(0L, await ScalarAsync(connection, "select count(*) from integrations.ingestion_jobs where tenant_id=@tenant", null, now, tenant.TenantId));
            Assert.Equal(0L, await ScalarAsync(connection, "select count(*) from analytics.projection_runs where tenant_id=@tenant", null, now, tenant.TenantId));
            for (int claim = 0; claim < 200; claim++)
            {
                object? claimedTenant = await ScalarAsync(connection,
                    "select tenant_id from integrations.claim_scheduled_job(gen_random_uuid(),60,@now,@only_tenants,@except_tenants)", controlScope, now);
                if (claimedTenant is null) break;
                Assert.NotEqual(tenant.TenantId, claimedTenant);
            }
            Assert.DoesNotContain(await new PostgresMqttSubscriptionStore(control).ListActiveAsync(default),
                x => x.TenantId == tenant.TenantId && controlScope.Allows(x.TenantId));

            // Without the scope the same call would have scheduled the retained copy: the guard is what stops it.
            await ScalarAsync(connection, "select integrations.schedule_due_jobs(@now,1000,3,null,null)", null, now);
            Assert.Equal(1L, await ScalarAsync(connection, "select count(*) from integrations.ingestion_jobs where tenant_id=@tenant", null, now, tenant.TenantId));
            await transaction.RollbackAsync();
        }

        // Placed (dedicated) database: the same tenant's rows are processed.
        WorkerTenantScope dedicatedScope = snapshot.ScopeFor(DedicatedKey);
        var ingestion = new PostgresScheduledIngestionStore(dedicated);
        await ingestion.ScheduleDueAsync(now, 1000, 3, dedicatedScope, default);
        Assert.NotNull(await DrainUntilAsync(() => ingestion.ClaimAsync(Guid.NewGuid(), now, 60, dedicatedScope, default),
            x => x.TenantId == tenant.TenantId));
        Assert.Contains(await new PostgresMqttSubscriptionStore(dedicated).ListActiveAsync(default),
            x => x.TenantId == tenant.TenantId && dedicatedScope.Allows(x.TenantId));

        // The scope for an unplaced tenant's dedicated rows is the mirror case: a tenant that lives in the
        // control database is never processed from a dedicated database.
        var unplaced = new SeededTenant(Guid.NewGuid());
        await SeedIntegrationTenantAsync(dedicated, unplaced);
        TenantPlacementSnapshot refreshed = await new PostgresTenantPlacementDirectory(registry).LoadAsync(default);
        WorkerTenantScope refreshedDedicated = refreshed.ScopeFor(DedicatedKey);
        Assert.False(refreshedDedicated.Allows(unplaced.TenantId));
        await ingestion.ScheduleDueAsync(now, 1000, 3, refreshedDedicated, default);
        await using var dedicatedConnection = new NpgsqlConnection(dedicated);
        await dedicatedConnection.OpenAsync();
        await SetTenantAsync(dedicatedConnection, unplaced.TenantId);
        Assert.Equal(0L, await ScalarAsync(dedicatedConnection, "select count(*) from integrations.ingestion_jobs where tenant_id=@tenant", null, now, unplaced.TenantId));
    }

    private sealed record SeededTenant(Guid TenantId)
    {
        public Guid NodeId { get; } = Guid.NewGuid();
        public Guid FarmId { get; } = Guid.NewGuid();
        public Guid ConnectionId { get; } = Guid.NewGuid();
        public Guid CredentialId { get; } = Guid.NewGuid();
        public Guid FeedId { get; } = Guid.NewGuid();
        public Guid ScheduleId { get; } = Guid.NewGuid();
    }

    private static TenantDatabaseRegistry Registry(string control, string dedicated)
    {
        Assert.NotEqual(new NpgsqlConnectionStringBuilder(control).Database, new NpgsqlConnectionStringBuilder(dedicated).Database);
        var options = new TenantDatabaseOptions { ControlDatabaseKey = "primary" };
        options.Connections[DedicatedKey] = dedicated;
        return new TenantDatabaseRegistry(Options.Create(options), new ConfigurationBuilder().Build(), control);
    }

    /// <summary>An MQTT connection with an active credential, a due feed and a due analytics schedule.</summary>
    private static async Task SeedIntegrationTenantAsync(string connectionString, SeededTenant tenant)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenant.TenantId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using var command = new NpgsqlCommand("""
            insert into platform.org_nodes(id,name,node_type,path,parent_id,tenant_id,created_at_utc,updated_at_utc,version)
            values(@node,'Routing test',1,cast(@path as ltree),null,@tenant,@now,@now,1);
            insert into farm.farms(id,organisation_node_id,name,code,country_code,time_zone,tenant_id,created_at_utc,updated_at_utc,version)
            values(@farm,@node,'Routing test farm',@code,'ZW','Africa/Harare',@tenant,@now,@now,1);
            insert into integrations.connections(id,provider_code,name,category,configuration_json,status,health,created_at,
                created_by,activated_at,tenant_id,created_at_utc,updated_at_utc,version)
            values(@connection,'mqtt','Routing test broker',3,cast('{"host":"broker.example.test"}' as jsonb),2,1,@now,
                'integration-test',@now,@tenant,@now,@now,1);
            insert into integrations.credential_versions(id,connection_id,credential_version,secret_provider,protected_reference,
                fingerprint,valid_from,created_at,created_by,status,tenant_id,created_at_utc,updated_at_utc,version)
            values(@credential,@connection,1,'test','routing-test','routing-test',@past,@now,'integration-test',1,@tenant,@now,@now,1);
            insert into integrations.feeds(id,connection_id,farm_id,feed_type,target_type,name,external_source_id,
                polling_interval_minutes,freshness_threshold_minutes,configuration_json,status,next_poll_at,
                tenant_id,created_at_utc,updated_at_utc,version)
            values(@feed,@connection,@farm,3,1,'Routing test feed','routing/test',60,120,cast('{"topic":"routing/test"}' as jsonb),1,@past,
                @tenant,@now,@now,1);
            insert into analytics.projection_schedules(id,farm_id,name,frequency,lookback_days,currency,projection_version,
                next_run_at,created_by,is_active,tenant_id,created_at_utc,updated_at_utc,version)
            values(@schedule,@farm,'Routing test schedule',1,7,'USD','routing-test',@past,'integration-test',true,@tenant,@now,@now,1);
            """, connection);
        command.Parameters.AddWithValue("node", tenant.NodeId);
        command.Parameters.AddWithValue("path", $"n{tenant.NodeId:N}");
        command.Parameters.AddWithValue("farm", tenant.FarmId);
        command.Parameters.AddWithValue("code", $"RT{tenant.FarmId:N}"[..12]);
        command.Parameters.AddWithValue("connection", tenant.ConnectionId);
        command.Parameters.AddWithValue("credential", tenant.CredentialId);
        command.Parameters.AddWithValue("feed", tenant.FeedId);
        command.Parameters.AddWithValue("schedule", tenant.ScheduleId);
        command.Parameters.AddWithValue("tenant", tenant.TenantId);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("past", now.AddMinutes(-5));
        await command.ExecuteNonQueryAsync();
    }

    private static async Task PlaceTenantAsync(string control, Guid tenantId, string databaseKey)
    {
        await using var connection = new NpgsqlConnection(control);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantId);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using var command = new NpgsqlCommand("""
            insert into enterprise.tenant_placements(id,region,database_key,mode,residency_country,is_primary,effective_from,
                effective_to,tenant_id,created_at_utc,updated_at_utc,version)
            values(gen_random_uuid(),'routing-test',@key,2,'ZW',true,@from,null,@tenant,@now,@now,1)
            """, connection);
        command.Parameters.AddWithValue("key", databaseKey);
        command.Parameters.AddWithValue("from", now.AddMinutes(-1));
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("now", now);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, WorkerTenantScope? scope,
        DateTimeOffset now, Guid? tenantId = null)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("now", now);
        if (tenantId is { } tenant) command.Parameters.AddWithValue("tenant", tenant);
        scope?.AddParameters(command.Parameters);
        return await command.ExecuteScalarAsync();
    }

    /// <summary>Claims one row at a time until the predicate matches; earlier runs may have left rows behind.</summary>
    private static async Task<T?> DrainUntilAsync<T>(Func<Task<T?>> claim, Func<T, bool> match) where T : class
    {
        for (int attempt = 0; attempt < 500; attempt++)
        {
            T? claimed = await claim();
            if (claimed is null) return null;
            if (match(claimed)) return claimed;
        }
        return null;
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
