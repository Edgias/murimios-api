using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;

/// <summary>
/// MurimiOS's own accounts (task 17) against a migrated PostgreSQL database, through the in-memory host.
/// Emailed links are read back from the protected outbox envelope, as the Worker would send them.
/// </summary>
public sealed class AccountAuthenticationIntegrationTests
{
    private const string Password = "correct horse battery staple";

    [IntegrationFact]
    public async Task Fresh_account_registers_confirms_enrols_totp_and_writes_without_the_development_header()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = NewEmail();

        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync("/api/v1/auth/register", new { email, password = Password, displayName = "Field Owner" })).StatusCode);
        HttpResponseMessage unconfirmed = await SignInAsync(anonymous, email, Password);
        await AssertErrorAsync(unconfirmed, HttpStatusCode.Forbidden, "email_not_confirmed");

        string confirmToken = await EmailedTokenAsync(factory, email, NotificationTemplateKeys.AccountEmailConfirmation);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/v1/auth/confirm-email", new { token = confirmToken })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/v1/auth/confirm-email", new { token = "0." + confirmToken })).StatusCode);

        JsonElement tokens = await ReadAsync(await SignInAsync(anonymous, email, Password));
        Assert.False(tokens.GetProperty("mfaSatisfied").GetBoolean());
        string subject = await SubjectAsync(factory, email);

        Guid tenantId = Guid.NewGuid();
        await AddMembershipAsync(factory, tenantId, subject, email, role: 1);
        using HttpClient user = BearerClient(factory, tokens.GetProperty("accessToken").GetString()!, tenantId);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/access/me")).StatusCode);
        await AssertErrorAsync(await CreateNodeAsync(user), HttpStatusCode.Forbidden, "mfa_required");

        JsonElement enrolment = await ReadAsync(await user.PostAsync("/api/v1/auth/mfa/totp", null));
        string key = enrolment.GetProperty("sharedKey").GetString()!;
        Assert.StartsWith("otpauth://totp/", enrolment.GetProperty("authenticatorUri").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/v1/auth/mfa/totp/verify", new { code = "000000" == Totp(key) ? "111111" : "000000" })).StatusCode);
        JsonElement enabled = await ReadAsync(await user.PostAsJsonAsync("/api/v1/auth/mfa/totp/verify", new { code = Totp(key) }));
        Assert.Equal(10, enabled.GetProperty("recoveryCodes").GetArrayLength());

        await AssertErrorAsync(await SignInAsync(anonymous, email, Password), HttpStatusCode.Unauthorized, "mfa_code_required");
        await AssertErrorAsync(await SignInAsync(anonymous, email, Password, twoFactorCode: "12345"), HttpStatusCode.Unauthorized, "mfa_code_invalid");
        JsonElement mfaTokens = await ReadAsync(await SignInAsync(anonymous, email, Password, twoFactorCode: Totp(key)));
        Assert.True(mfaTokens.GetProperty("mfaSatisfied").GetBoolean());
        using HttpClient mfaUser = BearerClient(factory, mfaTokens.GetProperty("accessToken").GetString()!, tenantId);
        Assert.Equal(HttpStatusCode.Created, (await CreateNodeAsync(mfaUser)).StatusCode);

        JsonElement status = await ReadAsync(await mfaUser.GetAsync("/api/v1/auth/mfa"));
        Assert.True(status.GetProperty("twoFactorEnabled").GetBoolean());
        Assert.Equal(10, status.GetProperty("recoveryCodesLeft").GetInt32());
        string recoveryCode = enabled.GetProperty("recoveryCodes")[0].GetString()!;
        JsonElement recovered = await ReadAsync(await SignInAsync(anonymous, email, Password, recoveryCode: recoveryCode));
        Assert.True(recovered.GetProperty("mfaSatisfied").GetBoolean());
        await AssertErrorAsync(await SignInAsync(anonymous, email, Password, recoveryCode: recoveryCode), HttpStatusCode.Unauthorized, "mfa_code_invalid");

        await using NpgsqlConnection connection = await AccountTenantConnectionAsync();
        Assert.Equal(0L, await ScalarAsync<long>(connection,
            "select count(*) from messaging.outbox_messages where strpos(payload::text,@token)>0", ("token", confirmToken)));
        Assert.Equal(0L, await ScalarAsync<long>(connection,
            "select count(*) from security.events where strpos(details_json::text,@token)>0", ("token", confirmToken)));
        Assert.True(await ScalarAsync<long>(connection,
            "select count(*) from security.events where subject=@subject and event_type='SignInSucceeded'", ("subject", subject)) >= 2);
        Assert.Equal(1L, await ScalarAsync<long>(connection,
            "select count(*) from security.events where subject=@subject and event_type='MfaEnabled'", ("subject", subject)));
    }

    [IntegrationFact]
    public async Task Wrong_passwords_lock_the_account_and_are_logged()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        string subject = await SubjectAsync(factory, email);

        await AssertErrorAsync(await SignInAsync(anonymous, NewEmail(), Password), HttpStatusCode.Unauthorized, "invalid_credentials");
        for (int attempt = 1; attempt < 5; attempt++)
            await AssertErrorAsync(await SignInAsync(anonymous, email, "wrong password value"), HttpStatusCode.Unauthorized, "invalid_credentials");
        await AssertErrorAsync(await SignInAsync(anonymous, email, "wrong password value"), HttpStatusCode.Unauthorized, "locked_out");
        await AssertErrorAsync(await SignInAsync(anonymous, email, Password), HttpStatusCode.Unauthorized, "locked_out");

        await using NpgsqlConnection connection = await AccountTenantConnectionAsync();
        Assert.Equal(4L, await ScalarAsync<long>(connection,
            "select count(*) from security.events where subject=@subject and event_type='SignInFailed' and outcome=2", ("subject", subject)) - 1);
        Assert.Equal(1L, await ScalarAsync<long>(connection,
            "select count(*) from security.events where subject=@subject and event_type='AccountLockedOut'", ("subject", subject)));
    }

    [IntegrationFact]
    public async Task Refresh_rotates_tokens_and_a_replayed_refresh_token_ends_the_session()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        JsonElement first = await ReadAsync(await SignInAsync(anonymous, email, Password));
        string firstRefresh = first.GetProperty("refreshToken").GetString()!;

        JsonElement second = await ReadAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = firstRefresh }));
        Assert.Equal(first.GetProperty("sessionId").GetGuid(), second.GetProperty("sessionId").GetGuid());
        Assert.NotEqual(firstRefresh, second.GetProperty("refreshToken").GetString());

        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = firstRefresh }), HttpStatusCode.Unauthorized, "session_revoked");
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = second.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "session_revoked");
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "not-a-token" }), HttpStatusCode.Unauthorized, "refresh_invalid");
    }

    [IntegrationFact]
    public async Task Refresh_after_the_session_lifetime_is_refused()
    {
        var clock = new ShiftableTimeProvider();
        await using var factory = new MurimiApiFactory();
        await using WebApplicationFactory<Program> shifted = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Authentication:Identity:SessionDays"] = "1" }));
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock));
        });
        using HttpClient anonymous = shifted.CreateClient();
        string email = await ConfirmedAccountAsync(shifted);
        JsonElement tokens = await ReadAsync(await SignInAsync(anonymous, email, Password));

        clock.Advance(TimeSpan.FromDays(2));
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = tokens.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "refresh_expired");
        using HttpClient expiredAccess = BearerClient(shifted, tokens.GetProperty("accessToken").GetString()!, null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await expiredAccess.GetAsync("/api/v1/auth/mfa")).StatusCode);
    }

    [IntegrationFact]
    public async Task Revoking_the_tenant_session_stops_access_and_refresh_immediately()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        string subject = await SubjectAsync(factory, email);
        Guid tenantId = Guid.NewGuid();
        await AddMembershipAsync(factory, tenantId, subject, email, role: 9);
        JsonElement tokens = await ReadAsync(await SignInAsync(anonymous, email, Password));
        using HttpClient user = BearerClient(factory, tokens.GetProperty("accessToken").GetString()!, tenantId);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/access/me")).StatusCode);

        using HttpClient admin = factory.CreateTenantClient(tenantId);
        JsonElement sessions = await ReadAsync(await admin.GetAsync("/api/v1/security/sessions"));
        Guid tenantSessionId = sessions.EnumerateArray().Single(x => x.GetProperty("subject").GetString() == subject).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/v1/security/sessions/{tenantSessionId}/revoke", new { reason = "Lost phone" })).StatusCode);

        await AssertErrorAsync(await user.GetAsync("/api/v1/access/me"), HttpStatusCode.Unauthorized, "session_revoked");
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = tokens.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "session_revoked");
    }

    [IntegrationFact]
    public async Task Sign_out_ends_the_session_for_access_and_refresh()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        string subject = await SubjectAsync(factory, email);
        Guid tenantId = Guid.NewGuid();
        await AddMembershipAsync(factory, tenantId, subject, email, role: 9);
        JsonElement tokens = await ReadAsync(await SignInAsync(anonymous, email, Password));
        using HttpClient user = BearerClient(factory, tokens.GetProperty("accessToken").GetString()!, tenantId);
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/api/v1/access/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync("/api/v1/auth/sign-out", null)).StatusCode);
        await AssertErrorAsync(await user.GetAsync("/api/v1/access/me"), HttpStatusCode.Unauthorized, "session_revoked");
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = tokens.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "session_revoked");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/v1/auth/sign-out", null)).StatusCode);
    }

    [IntegrationFact]
    public async Task Forgotten_and_changed_passwords_replace_the_old_password_and_end_sessions()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        JsonElement before = await ReadAsync(await SignInAsync(anonymous, email, Password));

        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot", new { email = NewEmail() })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot", new { email })).StatusCode);
        string resetToken = await EmailedTokenAsync(factory, email, NotificationTemplateKeys.AccountPasswordReset);
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/password/reset", new { token = resetToken, newPassword = "short" }),
            HttpStatusCode.BadRequest, "password_invalid");
        const string reset = "a brand new long passphrase";
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/v1/auth/password/reset", new { token = resetToken, newPassword = reset })).StatusCode);
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = before.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "session_revoked");
        await AssertErrorAsync(await SignInAsync(anonymous, email, Password), HttpStatusCode.Unauthorized, "invalid_credentials");

        JsonElement after = await ReadAsync(await SignInAsync(anonymous, email, reset));
        using HttpClient user = BearerClient(factory, after.GetProperty("accessToken").GetString()!, null);
        await AssertErrorAsync(await user.PostAsJsonAsync("/api/v1/auth/password/change", new { currentPassword = "not it at all", newPassword = Password }),
            HttpStatusCode.BadRequest, "current_password_invalid");
        Assert.Equal(HttpStatusCode.OK, (await user.PostAsJsonAsync("/api/v1/auth/password/change", new { currentPassword = reset, newPassword = Password })).StatusCode);
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = after.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "session_revoked");
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(anonymous, email, Password)).StatusCode);
    }

    [IntegrationFact]
    public async Task A_member_of_one_tenant_cannot_act_in_another_or_in_the_account_tenant()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        string subject = await SubjectAsync(factory, email);
        Guid tenantA = Guid.NewGuid();
        await AddMembershipAsync(factory, tenantA, subject, email, role: 1);
        string access = (await ReadAsync(await SignInAsync(anonymous, email, Password))).GetProperty("accessToken").GetString()!;

        using HttpClient inA = BearerClient(factory, access, tenantA);
        Assert.Equal(HttpStatusCode.OK, (await inA.GetAsync("/api/v1/access/me")).StatusCode);
        using HttpClient inB = BearerClient(factory, access, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await inB.GetAsync("/api/v1/access/me")).StatusCode);
        using HttpClient reserved = BearerClient(factory, access, AccountTenant.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await reserved.GetAsync("/api/v1/access/me")).StatusCode);
        using HttpClient noToken = factory.CreateClient();
        noToken.DefaultRequestHeaders.Add("X-Tenant-Id", tenantA.ToString());
        noToken.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "forged");
        Assert.Equal(HttpStatusCode.Unauthorized, (await noToken.GetAsync("/api/v1/access/me")).StatusCode);
    }

    [IntegrationFact]
    public async Task Verified_recovery_requires_a_password_reset_and_mfa_reenrolment()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        string email = await ConfirmedAccountAsync(factory);
        string subject = await SubjectAsync(factory, email);
        Guid tenantId = Guid.NewGuid();
        Guid membershipId = await AddMembershipAsync(factory, tenantId, subject, email, role: 9);
        JsonElement tokens = await ReadAsync(await SignInAsync(anonymous, email, Password));
        using HttpClient user = BearerClient(factory, tokens.GetProperty("accessToken").GetString()!, null);
        string key = (await ReadAsync(await user.PostAsync("/api/v1/auth/mfa/totp", null))).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await user.PostAsJsonAsync("/api/v1/auth/mfa/totp/verify", new { code = Totp(key) })).StatusCode);
        JsonElement mfaTokens = await ReadAsync(await SignInAsync(anonymous, email, Password, twoFactorCode: Totp(key)));

        using HttpClient admin = factory.CreateTenantClient(tenantId);
        JsonElement issue = await ReadAsync(await admin.PostAsJsonAsync("/api/v1/security/recovery-requests", new { membershipId, maximumAttempts = 3 }));
        JsonElement verified = await ReadAsync(await anonymous.PostAsJsonAsync("/api/public/v1/security/recovery/verify", new
        {
            tenantId, requestId = issue.GetProperty("recovery").GetProperty("id").GetGuid(), token = issue.GetProperty("secret").GetString()
        }));
        Assert.True(verified.GetProperty("passwordResetRequired").GetBoolean());
        Assert.False(verified.GetProperty("externalIdentityProviderActionRequired").GetBoolean());

        await AssertErrorAsync(await SignInAsync(anonymous, email, Password, twoFactorCode: Totp(key)), HttpStatusCode.Forbidden, "password_reset_required");
        await AssertErrorAsync(await anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = mfaTokens.GetProperty("refreshToken").GetString() }),
            HttpStatusCode.Unauthorized, "session_revoked");
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync("/api/v1/auth/password/forgot", new { email })).StatusCode);
        string resetToken = await EmailedTokenAsync(factory, email, NotificationTemplateKeys.AccountPasswordReset);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/v1/auth/password/reset", new { token = resetToken, newPassword = "recovered passphrase value" })).StatusCode);
        JsonElement after = await ReadAsync(await SignInAsync(anonymous, email, "recovered passphrase value"));
        Assert.False(after.GetProperty("mfaSatisfied").GetBoolean());
        using HttpClient reset = BearerClient(factory, after.GetProperty("accessToken").GetString()!, null);
        JsonElement mfa = await ReadAsync(await reset.GetAsync("/api/v1/auth/mfa"));
        Assert.False(mfa.GetProperty("twoFactorEnabled").GetBoolean());
        Assert.False(mfa.GetProperty("authenticatorConfigured").GetBoolean());
    }

    [IntegrationFact]
    public async Task Platform_operator_invites_the_first_owner_of_a_provisioned_tenant()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient anonymous = factory.CreateClient();
        Guid tenantId = Guid.NewGuid();
        using HttpClient operatorClient = factory.CreateTenantClient(tenantId);
        string email = NewEmail();
        await AssertErrorAsync(await operatorClient.PostAsJsonAsync("/api/v1/auth/tenant-owner-invitations", new { tenantId, email, displayName = "First Owner" }),
            HttpStatusCode.Conflict, "tenant_account_missing");
        Assert.Equal(HttpStatusCode.Created, (await operatorClient.PostAsJsonAsync("/api/v1/saas/account", new
        {
            legalName = "Owner Invitation Farm", displayName = "Invitation Farm", slug = $"invite-{Guid.NewGuid():N}",
            countryCode = "ZW", billingCurrency = "USD", timeZone = "Africa/Harare"
        })).StatusCode);

        JsonElement invited = await ReadAsync(await operatorClient.PostAsJsonAsync("/api/v1/auth/tenant-owner-invitations", new { tenantId, email, displayName = "First Owner" }));
        Assert.True(invited.GetProperty("accountCreated").GetBoolean());
        Assert.True(invited.GetProperty("passwordSetupEmailSent").GetBoolean());
        await AssertErrorAsync(await operatorClient.PostAsJsonAsync("/api/v1/auth/tenant-owner-invitations", new { tenantId, email = NewEmail(), displayName = "Second" }),
            HttpStatusCode.Conflict, "tenant_has_owner");

        await AssertErrorAsync(await SignInAsync(anonymous, email, Password), HttpStatusCode.Unauthorized, "invalid_credentials");
        string token = await EmailedTokenAsync(factory, email, NotificationTemplateKeys.AccountInvitation, tenantId);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/v1/auth/password/reset", new { token, newPassword = Password })).StatusCode);
        JsonElement tokens = await ReadAsync(await SignInAsync(anonymous, email, Password));
        using HttpClient owner = BearerClient(factory, tokens.GetProperty("accessToken").GetString()!, tenantId);
        // The SaaS account path is exempt from subscription gating, so it shows the owner binding on its own.
        JsonElement account = await ReadAsync(await owner.GetAsync("/api/v1/saas/account"));
        Assert.Equal("Invitation Farm", account.GetProperty("displayName").GetString());
        await using (var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString))
        {
            await connection.OpenAsync();
            await SetTenantAsync(connection, tenantId);
            Assert.Equal(1L, await ScalarAsync<long>(connection, "select count(*) from access.memberships where external_subject=@s and role=1 and status=2",
                ("s", await SubjectAsync(factory, email))));
        }

        using HttpClient plainUser = BearerClient(factory, tokens.GetProperty("accessToken").GetString()!, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await plainUser.PostAsJsonAsync("/api/v1/auth/tenant-owner-invitations",
            new { tenantId = Guid.NewGuid(), email = NewEmail(), displayName = "Nope" })).StatusCode);
    }

    [IntegrationFact]
    public async Task Configured_platform_operator_provisions_and_invites_with_mfa_and_no_membership()
    {
        string operatorEmail = NewEmail();
        await using var factory = new MurimiApiFactory();
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Authentication:Identity:PlatformOperatorEmails:0"] = operatorEmail.ToUpperInvariant() })));
        using HttpClient anonymous = host.CreateClient();
        using (HttpClient register = host.CreateClient())
        {
            Assert.Equal(HttpStatusCode.Accepted, (await register.PostAsJsonAsync("/api/v1/auth/register", new { email = operatorEmail, password = Password, displayName = "Operator" })).StatusCode);
            string confirm = await EmailedTokenAsync(host, operatorEmail, NotificationTemplateKeys.AccountEmailConfirmation);
            Assert.Equal(HttpStatusCode.OK, (await register.PostAsJsonAsync("/api/v1/auth/confirm-email", new { token = confirm })).StatusCode);
        }
        Guid tenantId = Guid.NewGuid();
        object account = new { legalName = "Operator Farm", displayName = "Operator Farm", slug = $"op-{Guid.NewGuid():N}", countryCode = "KE", billingCurrency = "KES", timeZone = "Africa/Nairobi" };

        JsonElement passwordOnly = await ReadAsync(await SignInAsync(anonymous, operatorEmail, Password));
        using HttpClient weak = BearerClient(host, passwordOnly.GetProperty("accessToken").GetString()!, tenantId);
        await AssertErrorAsync(await weak.PostAsJsonAsync("/api/v1/saas/account", account), HttpStatusCode.Forbidden, "mfa_required");
        Assert.Equal(HttpStatusCode.Forbidden, (await weak.GetAsync("/api/v1/access/memberships")).StatusCode);
        await AssertErrorAsync(await weak.PostAsJsonAsync("/api/v1/auth/tenant-owner-invitations", new { tenantId, email = NewEmail(), displayName = "Owner" }),
            HttpStatusCode.Forbidden, "mfa_required");

        string key = (await ReadAsync(await weak.PostAsync("/api/v1/auth/mfa/totp", null))).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await weak.PostAsJsonAsync("/api/v1/auth/mfa/totp/verify", new { code = Totp(key) })).StatusCode);
        JsonElement strong = await ReadAsync(await SignInAsync(anonymous, operatorEmail, Password, twoFactorCode: Totp(key)));
        using HttpClient op = BearerClient(host, strong.GetProperty("accessToken").GetString()!, tenantId);
        Assert.Equal(HttpStatusCode.Created, (await op.PostAsJsonAsync("/api/v1/saas/account", account)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await op.PostAsJsonAsync("/api/v1/auth/tenant-owner-invitations", new { tenantId, email = NewEmail(), displayName = "Owner" })).StatusCode);
    }

    [IntegrationFact]
    public async Task Identity_tables_are_global_and_reachable_only_through_granted_runtime_access()
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        Assert.Equal(0L, await ScalarAsync<long>(connection, """
            select count(*) from information_schema.columns where table_schema='identity' and column_name='tenant_id'
            """));
        Assert.Equal(0L, await ScalarAsync<long>(connection, """
            select count(*) from pg_class c join pg_namespace n on n.oid=c.relnamespace
            where n.nspname='identity' and c.relkind='r' and (c.relrowsecurity or c.relforcerowsecurity)
            """));
        foreach (string table in new[] { "users", "user_claims", "user_logins", "user_tokens", "sessions" })
            Assert.True(await ScalarAsync<bool>(connection,
                "select has_table_privilege(current_user, 'identity.' || @table, 'SELECT,INSERT,UPDATE,DELETE')", ("table", table)), table);
        Assert.False(await ScalarAsync<bool>(connection,
            "select has_table_privilege(current_user, 'identity.__ef_migrations_history', 'INSERT')"));
        await using var duplicate = new NpgsqlCommand("""
            insert into identity.users(id,display_name,password_reset_required,created_at,email_confirmed,phone_number_confirmed,
                two_factor_enabled,lockout_enabled,access_failed_count,normalized_user_name)
            values(gen_random_uuid(),'a',false,now(),false,false,false,true,0,'DUPLICATE@EXAMPLE.TEST'),
                  (gen_random_uuid(),'b',false,now(),false,false,false,true,0,'DUPLICATE@EXAMPLE.TEST')
            """, connection);
        Assert.Equal("23505", (await Assert.ThrowsAsync<PostgresException>(() => duplicate.ExecuteNonQueryAsync())).SqlState);
    }

    [Fact]
    public void Production_configuration_fails_closed()
    {
        var production = new HostEnvironment("Production");
        static IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(x => x.Key, x => (string?)x.Value)).Build();
        var options = new EdgIQ.MurimiOS.API.Infrastructure.Tenancy.IdentitySecurityOptions();

        // MurimiOS-issued tokens need no external authority; account emails need an HTTPS link base.
        options.Validate(production, Config(("Notifications:Links:BaseUrl", "https://app.murimios.example")));
        Assert.Throws<InvalidOperationException>(() => options.Validate(production, Config()));
        Assert.Throws<InvalidOperationException>(() => options.Validate(production, Config(("Notifications:Links:BaseUrl", "http://app.murimios.example"))));
        Assert.Throws<InvalidOperationException>(() => options.Validate(production, Config(
            ("Notifications:Links:BaseUrl", "https://app.murimios.example"), ("Authentication:Authority", "http://idp.example"))));
        Assert.Throws<InvalidOperationException>(() => new EdgIQ.MurimiOS.API.Infrastructure.Tenancy.IdentitySecurityOptions { RequireMfaForWrites = false }
            .Validate(production, Config(("Notifications:Links:BaseUrl", "https://app.murimios.example"))));

        var identity = new EdgIQ.MurimiOS.Infrastructure.Identity.Accounts.AccountIdentityOptions();
        identity.Validate(isDevelopment: false);
        Assert.Throws<InvalidOperationException>(() => new EdgIQ.MurimiOS.Infrastructure.Identity.Accounts.AccountIdentityOptions { PasswordRequiredLength = 8 }.Validate(false));
        Assert.Throws<InvalidOperationException>(() => new EdgIQ.MurimiOS.Infrastructure.Identity.Accounts.AccountIdentityOptions { RequireConfirmedEmail = false }.Validate(false));
        Assert.Throws<InvalidOperationException>(() => new EdgIQ.MurimiOS.Infrastructure.Identity.Accounts.AccountIdentityOptions { AccessTokenMinutes = 600 }.Validate(true));
        new EdgIQ.MurimiOS.Infrastructure.Identity.Accounts.AccountIdentityOptions { PasswordRequiredLength = 8 }.Validate(isDevelopment: true);
    }

    private sealed class HostEnvironment(string name) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "MurimiOS.API";
        public string WebRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private static string NewEmail() => $"account-{Guid.NewGuid():N}@example.test";

    private static async Task<string> ConfirmedAccountAsync(WebApplicationFactory<Program> factory)
    {
        using HttpClient anonymous = factory.CreateClient();
        string email = NewEmail();
        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync("/api/v1/auth/register", new { email, password = Password, displayName = "Test Account" })).StatusCode);
        string token = await EmailedTokenAsync(factory, email, NotificationTemplateKeys.AccountEmailConfirmation);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsJsonAsync("/api/v1/auth/confirm-email", new { token })).StatusCode);
        return email;
    }

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string email, string password,
        string? twoFactorCode = null, string? recoveryCode = null) =>
        client.PostAsJsonAsync("/api/v1/auth/sign-in", new { email, password, twoFactorCode, recoveryCode });

    private static HttpClient BearerClient(WebApplicationFactory<Program> factory, string accessToken, Guid? tenantId)
    {
        HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (tenantId is { } id) client.DefaultRequestHeaders.Add("X-Tenant-Id", id.ToString());
        return client;
    }

    private static async Task<Guid> AddMembershipAsync(MurimiApiFactory factory, Guid tenantId, string subject, string email, int role)
    {
        using HttpClient admin = factory.CreateTenantClient(tenantId);
        HttpResponseMessage created = await admin.PostAsJsonAsync("/api/v1/access/memberships", new
        {
            externalSubject = subject, displayName = "Account Member", email, role, status = 2,
            scopeOrganisationNodeId = (Guid?)null, permissionGrants = Array.Empty<string>()
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await ReadAsync(created)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CreateNodeAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/v1/organisation/nodes", new { parentId = (Guid?)null, name = $"Account Root {Guid.NewGuid():N}", nodeType = 1 });

    private static async Task<string> SubjectAsync(WebApplicationFactory<Program> factory, string email)
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        return (await ScalarAsync<Guid>(connection, "select id from identity.users where normalized_email=upper(@email)", ("email", email))).ToString();
    }

    /// <summary>The token from the newest queued email of <paramref name="templateKey"/> to <paramref name="email"/>.</summary>
    private static async Task<string> EmailedTokenAsync(WebApplicationFactory<Program> factory, string email, string templateKey, Guid? tenantId = null)
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, tenantId ?? AccountTenant.Id);
        string payload = await ScalarAsync<string>(connection, """
            select o.payload::text from notifications.notification_deliveries d
            join messaging.outbox_messages o on o.id=d.outbox_message_id
            where d.recipient_hash=@hash and d.template_key=@template order by d.requested_at desc limit 1
            """, ("hash", NotificationDeliveryRequests.HashRecipient(email)), ("template", templateKey));
        var protector = factory.Services.GetRequiredService<INotificationPayloadProtector>();
        NotificationDeliveryEnvelope envelope = NotificationDeliveryRequests.ReadEnvelope(protector,
            NotificationDeliveryRequests.ReadOutboxPayload(payload).Envelope);
        Assert.Equal(email, envelope.Recipient);
        string url = envelope.Values["actionUrl"];
        Assert.StartsWith("https://app.murimios.test/account/", url);
        return Uri.UnescapeDataString(url[(url.IndexOf("#token=", StringComparison.Ordinal) + "#token=".Length)..]);
    }

    private static async Task<NpgsqlConnection> AccountTenantConnectionAsync()
    {
        var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, AccountTenant.Id);
        return connection;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {(int)status} {code}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(code, JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());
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

    /// <summary>RFC 6238 code for the Base32 key Identity issues (SHA-1, 30-second steps, 6 digits).</summary>
    private static string Totp(string base32Key)
    {
        string clean = base32Key.Replace(" ", "", StringComparison.Ordinal).TrimEnd('=').ToUpperInvariant();
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in clean)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        long step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        byte[] counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        byte[] hash = HMACSHA1.HashData(bytes.ToArray(), counter);
        int offset = hash[^1] & 0x0f;
        int binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class ShiftableTimeProvider : TimeProvider
    {
        private TimeSpan offset;
        public void Advance(TimeSpan by) => offset += by;
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + offset;
    }
}
