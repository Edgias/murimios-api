using System.Net;
using System.Text;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.TenantMembership;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Identity;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationCredential = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredential;
using TenantMembership = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantMembership;

/// <summary>The shared OAuth connection pieces used by the John Deere (task 20) and QuickBooks (task 19) connectors.</summary>
public sealed class OAuthConnectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Refused_grant_moves_connection_to_needs_reconnect_and_authorising_again_reactivates_it()
    {
        var connection = new IntegrationConnection(Guid.NewGuid(), "john-deere", "Deere", IntegrationCategory.Machinery, "{}", Now, "owner");
        connection.Activate(Now);
        connection.RequireReconnect(Now.AddHours(1), IProviderAccessTokenSource.ReconnectRequiredCode, "revoked");
        Assert.Equal(IntegrationConnectionStatus.NeedsReconnect, connection.Status);
        Assert.Equal(IntegrationHealth.Degraded, connection.Health);
        connection.Activate(Now.AddHours(2));
        Assert.Equal(IntegrationConnectionStatus.Active, connection.Status);
        connection.Disable(Now.AddHours(3), "owner");
        Assert.Throws<InvalidOperationException>(() => connection.RequireReconnect(Now, "x", "y"));
    }

    [Fact]
    public void State_round_trips_and_rejects_tampering()
    {
        var states = new OAuthStateProtector(new EphemeralDataProtectionProvider());
        var state = new OAuthState(Guid.NewGuid(), Guid.NewGuid(), "verifier", "nonce", Now);
        string text = states.Protect(state);
        Assert.Equal(state, states.Unprotect(text));
        Assert.Null(states.Unprotect(text[..^4] + "AAAA"));
        Assert.Null(states.Unprotect("not-a-state"));
    }

    [Fact]
    public async Task Token_endpoint_maps_success_rotation_revocation_and_throttling()
    {
        var handler = new QueueHandler(
            Json(HttpStatusCode.OK, """{"access_token":"a1","expires_in":43200,"refresh_token":"r2","scope":"ag1 offline_access"}"""),
            Json(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"The refresh token is invalid or expired."}"""),
            Json(HttpStatusCode.TooManyRequests, """{"error":"rate_limited"}"""));
        var client = new OAuthTokenEndpointClient(new HttpClient(handler), new FixedClock(Now));
        OAuthClientSettings settings = Settings();

        OAuthTokenResponse issued = await client.RefreshAsync(settings, "r1", CancellationToken.None);
        Assert.Equal("a1", issued.AccessToken);
        Assert.Equal("r2", issued.RefreshToken);
        Assert.Equal(Now.AddHours(12), issued.AccessTokenExpiresAt);
        Assert.Equal("refresh_token", handler.Forms[0]["grant_type"]);
        Assert.StartsWith("Basic ", handler.Authorizations[0]);

        var revoked = await Assert.ThrowsAsync<OAuthGrantRevokedException>(() => client.RefreshAsync(settings, "r2", CancellationToken.None));
        Assert.DoesNotContain("r2", revoked.Message);
        var throttled = await Assert.ThrowsAsync<ProviderAdapterException>(() => client.RefreshAsync(settings, "r2", CancellationToken.None));
        Assert.True(throttled.Retriable);
        Assert.Equal(429, throttled.HttpStatusCode);
    }

    [Fact]
    public async Task Request_body_client_authentication_sends_credentials_as_form_fields_not_basic()
    {
        var handler = new QueueHandler(
            Json(HttpStatusCode.OK, """{"access_token":"a1","expires_in":3600,"refresh_token":"r2"}"""),
            Json(HttpStatusCode.OK, """{"access_token":"a2","expires_in":3600}"""));
        var client = new OAuthTokenEndpointClient(new HttpClient(handler), new FixedClock(Now));
        OAuthClientSettings settings = Settings();
        settings.ClientAuthentication = OAuthClientAuthentication.RequestBody;

        await client.ExchangeCodeAsync(settings, "code-1", "verifier", CancellationToken.None);
        await client.RefreshAsync(settings, "r1", CancellationToken.None);
        Assert.All(handler.Authorizations, x => Assert.Equal(string.Empty, x));
        Assert.All(handler.Forms, form => Assert.Equal((settings.ClientId, settings.ClientSecret, settings.RedirectUri),
            (form["client_id"], form["client_secret"], form["redirect_uri"])));
        Assert.Equal(("authorization_code", "code-1"), (handler.Forms[0]["grant_type"], handler.Forms[0]["code"]));
        Assert.Equal(("refresh_token", "r1"), (handler.Forms[1]["grant_type"], handler.Forms[1]["refresh_token"]));
    }

    [Fact]
    public void Authorization_uri_carries_pkce_state_and_scopes()
    {
        Uri uri = Settings().AuthorizationUri("st", "challenge", [new("prompt", "login")]);
        string query = uri.Query;
        Assert.Contains("response_type=code", query);
        Assert.Contains("code_challenge=challenge", query);
        Assert.Contains("code_challenge_method=S256", query);
        Assert.Contains("scope=ag1%20offline_access", query);
        Assert.Contains("state=st", query);
        Assert.Contains("prompt=login", query);
    }

    [Fact]
    public async Task Access_token_is_refreshed_once_cached_and_a_rotated_refresh_token_is_persisted()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        fixture.Profile.Responses.Enqueue(new OAuthTokenResponse("access-1", Now.AddHours(12), "refresh-2", null, "ag1"));

        OAuthAccess first = await fixture.Service.GetAccessAsync(fixture.ConnectionId, CancellationToken.None);
        OAuthAccess second = await fixture.Service.GetAccessAsync(fixture.ConnectionId, CancellationToken.None);

        Assert.Equal("access-1", first.AccessToken);
        Assert.Equal("access-1", second.AccessToken);
        Assert.Equal(["refresh-1"], fixture.Profile.RefreshTokens);
        IntegrationCredential[] credentials = await fixture.Db.IntegrationCredentials.AsNoTracking().OrderBy(x => x.CredentialVersion).ToArrayAsync();
        Assert.Equal(2, credentials.Length);
        Assert.Equal(IntegrationCredentialStatus.Superseded, credentials[0].Status);
        Assert.Equal(IntegrationCredentialStatus.Active, credentials[1].Status);
        Assert.Equal("refresh-2", OAuthCredentialSecret.TryParse(fixture.Protector.Unprotect(credentials[1].ProtectedReference))!.RefreshToken);

        fixture.Profile.Responses.Enqueue(new OAuthTokenResponse("access-2", Now.AddHours(12), null, null, null));
        OAuthAccess forced = await fixture.Service.RefreshAfterUnauthorizedAsync(fixture.ConnectionId, "access-1", CancellationToken.None);
        Assert.Equal("access-2", forced.AccessToken);
        Assert.Equal(["refresh-1", "refresh-2"], fixture.Profile.RefreshTokens);
        Assert.Equal(2, await fixture.Db.IntegrationCredentials.CountAsync());
    }

    [Fact]
    public async Task Revoked_grant_requires_reconnect_revokes_credential_and_notifies_integration_managers()
    {
        await using Fixture fixture = await Fixture.CreateAsync();
        fixture.Profile.Revoked = true;

        var failure = await Assert.ThrowsAsync<ProviderAdapterException>(() => fixture.Service.GetAccessAsync(fixture.ConnectionId, CancellationToken.None));

        Assert.Equal(IProviderAccessTokenSource.ReconnectRequiredCode, failure.Code);
        Assert.False(failure.Retriable);
        fixture.Db.ChangeTracker.Clear();
        IntegrationConnection connection = await fixture.Db.IntegrationConnections.SingleAsync();
        Assert.Equal(IntegrationConnectionStatus.NeedsReconnect, connection.Status);
        Assert.Equal(IntegrationCredentialStatus.Revoked, (await fixture.Db.IntegrationCredentials.SingleAsync()).Status);
        var notification = Assert.Single(await fixture.Db.Notifications.ToArrayAsync());
        Assert.Equal(fixture.ManagerId, notification.RecipientMembershipId);
        Assert.Contains(await fixture.Db.OutboxMessages.ToArrayAsync(), x => x.Type == OAuthAccessTokenService.ReconnectEventType);

        var again = await Assert.ThrowsAsync<ProviderAdapterException>(() => fixture.Service.GetAccessAsync(fixture.ConnectionId, CancellationToken.None));
        Assert.Equal(IProviderAccessTokenSource.ReconnectRequiredCode, again.Code);
        Assert.Equal(1, fixture.Profile.Calls);
    }

    private static OAuthClientSettings Settings() => new()
    {
        ClientId = "client", ClientSecret = "secret", AuthorizationEndpoint = "https://auth.example/authorize",
        TokenEndpoint = "https://auth.example/token", RedirectUri = "https://app.example/oauth/callback", Scopes = "ag1 offline_access"
    };

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Fixture : IAsyncDisposable
    {
        public required PlatformDbContext Db { get; init; }
        public required OAuthAccessTokenService Service { get; init; }
        public required FakeProfile Profile { get; init; }
        public required IntegrationCredentialProtector Protector { get; init; }
        public Guid ConnectionId { get; init; }
        public Guid ManagerId { get; init; }

        public static async Task<Fixture> CreateAsync()
        {
            Guid tenantId = Guid.NewGuid();
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
            var db = new PlatformDbContext(options, new TestTenantContext(tenantId));
            var protector = new IntegrationCredentialProtector(new EphemeralDataProtectionProvider());
            var connection = new IntegrationConnection(Guid.NewGuid(), "fake-oauth", "Fake", IntegrationCategory.Machinery, "{}", Now, "owner");
            connection.Activate(Now);
            (string reference, string fingerprint) = protector.Protect(OAuthCredentialSecret.Create("refresh-1", "ag1", Now).Serialize());
            db.IntegrationConnections.Add(connection);
            db.IntegrationCredentials.Add(new IntegrationCredential(Guid.NewGuid(), connection.Id, 1, OAuthCredentialSecret.SecretProvider,
                reference, fingerprint, Now.AddDays(-1), null, Now.AddDays(-1), "owner"));
            var manager = new TenantMembership(Guid.NewGuid(), "sub-owner", "Owner", null, TenantRole.Owner, MembershipStatus.Active);
            db.TenantMemberships.Add(manager);
            db.TenantMemberships.Add(new TenantMembership(Guid.NewGuid(), "sub-viewer", "Viewer", null, TenantRole.Viewer, MembershipStatus.Active));
            await db.SaveChangesAsync();
            var profile = new FakeProfile();
            var service = new OAuthAccessTokenService(db, [profile], protector, new OAuthAccessTokenCache(), new TestTenantContext(tenantId),
                new FixedClock(Now), NullLogger<OAuthAccessTokenService>.Instance);
            return new Fixture { Db = db, Service = service, Profile = profile, Protector = protector, ConnectionId = connection.Id, ManagerId = manager.Id };
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class FakeProfile : IOAuthProviderProfile
    {
        public Queue<OAuthTokenResponse> Responses { get; } = new();
        public List<string> RefreshTokens { get; } = [];
        public bool Revoked { get; set; }
        public int Calls { get; private set; }
        public string ProviderCode => "fake-oauth";
        public Uri BuildAuthorizationUri(string state, string codeChallenge) => new("https://auth.example/authorize");
        public Task<OAuthTokenResponse> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken) =>
            Task.FromResult(Responses.Dequeue());
        public Task<OAuthTokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
        {
            Calls++;
            if (Revoked) throw new OAuthGrantRevokedException("invalid_grant");
            RefreshTokens.Add(refreshToken);
            return Task.FromResult(Responses.Dequeue());
        }
        public IReadOnlyDictionary<string, string> ConfigurationFromCallback(IReadOnlyDictionary<string, string> parameters, OAuthTokenResponse tokens) =>
            new Dictionary<string, string>();
    }

    private sealed class QueueHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> queue = new(responses);
        public List<Dictionary<string, string>> Forms { get; } = [];
        public List<string> Authorizations { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Forms.Add(body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2))
                .ToDictionary(x => Uri.UnescapeDataString(x[0]), x => Uri.UnescapeDataString(x.Length > 1 ? x[1] : string.Empty)));
            Authorizations.Add(request.Headers.Authorization?.ToString() ?? string.Empty);
            return queue.Dequeue();
        }
    }

    private sealed class TestTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
        public bool IsResolved => true;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
