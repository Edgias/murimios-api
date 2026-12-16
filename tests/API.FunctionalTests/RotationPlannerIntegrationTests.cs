using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;

public sealed class RotationPlannerIntegrationTests
{
    [IntegrationFact]
    public async Task Rotation_tables_are_forced_rls_and_rules_stay_inside_their_tenant()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantA = Guid.NewGuid(), tenantB = Guid.NewGuid(), ruleId = Guid.NewGuid();
        using HttpClient clientA = factory.CreateTenantClient(tenantA);
        HttpResponseMessage created = await clientA.PostAsJsonAsync("/api/v1/crop-planning/rotation-rules", new
        {
            ruleId,
            name = "No brassica within four seasons",
            kind = 1,
            severity = 2,
            subjectType = 2,
            subject = "Brassica",
            seasons = 4
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using HttpClient clientB = factory.CreateTenantClient(tenantB);
        HttpResponseMessage otherList = await clientB.GetAsync("/api/v1/crop-planning/rotation-rules?includeHistory=true");
        Assert.Equal(HttpStatusCode.OK, otherList.StatusCode);
        Assert.DoesNotContain(ruleId.ToString(), await otherList.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound,
            (await clientB.PostAsync($"/api/v1/crop-planning/rotation-rules/{ruleId}/retire", null)).StatusCode);

        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        Assert.True(await ScalarAsync<bool>(connection, """
            select count(*) = 3 and bool_and(c.relrowsecurity and c.relforcerowsecurity)
            from pg_class c join pg_namespace n on n.oid=c.relnamespace
            where n.nspname='planning' and c.relname in ('rotation_rules','rotation_plans','rotation_plan_entries')
            """));

        await SetTenantAsync(connection, tenantB);
        Assert.Equal(0L, await ScalarAsync<long>(connection,
            "select count(*) from planning.rotation_rules where rule_id=@rule", ("rule", ruleId)));
        await SetTenantAsync(connection, tenantA);
        Assert.Equal(1L, await ScalarAsync<long>(connection,
            "select count(*) from planning.rotation_rules where rule_id=@rule", ("rule", ruleId)));
        await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<int>(connection,
            "delete from planning.rotation_rules where rule_id=@rule returning 1", ("rule", ruleId)));
    }

    [IntegrationFact]
    public async Task Rotation_plan_round_trip_flags_blocking_rules_against_recorded_history()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid(), farmId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        {
            id = farmId,
            name = "Rotation Integration Farm",
            code = $"RO{farmId:N}"[..12],
            countryCode = "ZW",
            timeZone = "Africa/Harare"
        })).StatusCode);

        Guid fieldId = Guid.NewGuid();
        Guid[] seasons = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        await using (var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString))
        {
            await connection.OpenAsync();
            await SetTenantAsync(connection, tenantId);
            await ExecuteAsync(connection, """
                insert into farm.fields(id,farm_id,name,tenant_id,created_at_utc,updated_at_utc,version)
                values(@field,@farm,'Rotation block',@tenant,now(),now(),1)
                """, ("field", fieldId), ("farm", farmId), ("tenant", tenantId));
            for (int index = 0; index < seasons.Length; index++)
            {
                await ExecuteAsync(connection, """
                    insert into production.seasons(id,farm_id,name,starts_on,ends_on,status,tenant_id,created_at_utc,updated_at_utc,version)
                    values(@season,@farm,@name,@starts,@ends,1,@tenant,now(),now(),1)
                    """, ("season", seasons[index]), ("farm", farmId), ("name", $"Season {index}"),
                    ("starts", new DateOnly(2027 + index, 10, 1)), ("ends", new DateOnly(2028 + index, 5, 31)), ("tenant", tenantId));
            }
        }

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/crop-planning/rotation-rules", new
        {
            name = "No maize after maize",
            kind = 2,
            severity = 2,
            subjectType = 1,
            subject = "Maize",
            followingSubjectType = 1,
            followingSubject = "Maize"
        })).StatusCode);
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/v1/crop-planning/farms/{farmId}/rotation-plans", new
        {
            name = "Three-season rotation",
            entries = new object[]
            {
                new { fieldId, seasonId = seasons[0], crop = "Maize" },
                new { fieldId, seasonId = seasons[1], crop = "maize" },
                new { fieldId, seasonId = seasons[2], crop = (string?)null }
            }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid planId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plan").GetProperty("id").GetGuid();

        JsonElement evaluation = await client.GetFromJsonAsync<JsonElement>($"/api/v1/crop-planning/rotation-plans/{planId}/evaluation");
        Assert.True(evaluation.GetProperty("hasBlockingViolations").GetBoolean());
        Assert.Equal(1, evaluation.GetProperty("violations").GetArrayLength());

        HttpResponseMessage approve = await client.PostAsync($"/api/v1/crop-planning/rotation-plans/{planId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/crop-planning/rotation-plans/{planId}/draft", new
        {
            entries = new object[]
            {
                new { fieldId, seasonId = seasons[0], crop = "Maize" },
                new { fieldId, seasonId = seasons[1], crop = "Soybean" },
                new { fieldId, seasonId = seasons[2], crop = "Maize" }
            }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/crop-planning/rotation-plans/{planId}/approve", null)).StatusCode);
        JsonElement detail = await client.GetFromJsonAsync<JsonElement>($"/api/v1/crop-planning/rotation-plans/{planId}");
        Assert.Equal(3, detail.GetProperty("entries").GetArrayLength());
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, Guid tenantId)
    {
        await using var command = new NpgsqlCommand("select set_config('app.tenant_id',@tenant,false)", connection);
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}
