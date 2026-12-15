using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;

public sealed class NotificationDeliveryIntegrationTests
{
    [IntegrationFact]
    public async Task Requested_invitation_email_is_queued_under_forced_rls_without_the_raw_token()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantA);

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/supplier-portal/invitations", new
        {
            supplierName = "RLS Delivery Supplier",
            email = $"rls-{Guid.NewGuid():N}@supplier.example",
            expiresAt = DateTimeOffset.UtcNow.AddDays(2),
            sendEmail = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string token = body.RootElement.GetProperty("token").GetString()!;
        Guid invitationId = body.RootElement.GetProperty("invitation").GetProperty("id").GetGuid();

        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantA);
        Guid deliveryId = await ScalarAsync<Guid>(connection,
            "select id from notifications.notification_deliveries where subject_id=@id", ("id", invitationId));
        Assert.Equal(1L, await ScalarAsync<long>(connection,
            "select count(*) from notifications.notification_delivery_events where delivery_id=@id and status=1", ("id", deliveryId)));
        Assert.Equal(0L, await ScalarAsync<long>(connection, """
            select count(*) from messaging.outbox_messages where tenant_id=@tenant and strpos(payload::text,@token)>0
            """, ("tenant", tenantA), ("token", token)));
        Assert.Equal(1L, await ScalarAsync<long>(connection, """
            select count(*) from messaging.outbox_messages where tenant_id=@tenant and type='Notification.DeliveryRequested'
            """, ("tenant", tenantA)));

        await SetTenantAsync(connection, tenantB);
        Assert.Equal(0L, await ScalarAsync<long>(connection,
            "select count(*) from notifications.notification_deliveries where id=@id", ("id", deliveryId)));
        Assert.Equal(0L, await ScalarAsync<long>(connection,
            "select count(*) from notifications.notification_delivery_events where delivery_id=@id", ("id", deliveryId)));

        await using (NpgsqlTransaction transaction = await connection.BeginTransactionAsync())
        {
            await using var insert = new NpgsqlCommand("""
                insert into notifications.notification_deliveries(id,outbox_message_id,channel,category,template_key,recipient_hash,
                    status,attempts,requested_at,tenant_id,created_at_utc,updated_at_utc,version)
                values(@id,@outbox,'email','x','notification',repeat('a',64),1,0,now(),@tenant,now(),now(),1)
                """, connection, transaction);
            insert.Parameters.AddWithValue("id", Guid.NewGuid());
            insert.Parameters.AddWithValue("outbox", Guid.NewGuid());
            insert.Parameters.AddWithValue("tenant", tenantA);
            PostgresException failure = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
            Assert.Equal("42501", failure.SqlState);
            await transaction.RollbackAsync();
        }

        await SetTenantAsync(connection, tenantA);
        await using (NpgsqlTransaction transaction = await connection.BeginTransactionAsync())
        {
            await using var update = new NpgsqlCommand(
                "update notifications.notification_delivery_events set attempt=9 where delivery_id=@id", connection, transaction);
            update.Parameters.AddWithValue("id", deliveryId);
            await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
            await transaction.RollbackAsync();
        }

        using HttpClient listClient = factory.CreateTenantClient(tenantA);
        HttpResponseMessage list = await listClient.GetAsync("/api/v1/notification-deliveries?status=1");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains(deliveryId.ToString(), await list.Content.ReadAsStringAsync());
    }

    [IntegrationFact]
    public async Task Delivery_tables_are_forced_rls()
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        Assert.True(await ScalarAsync<bool>(connection, """
            select bool_and(c.relrowsecurity and c.relforcerowsecurity)
            from pg_class c join pg_namespace n on n.oid=c.relnamespace
            where n.nspname='notifications' and c.relname in ('notification_deliveries','notification_delivery_events')
            """));
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, Guid tenantId)
    {
        await using var command = new NpgsqlCommand("select set_config('app.tenant_id',@tenant,false)", connection);
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
