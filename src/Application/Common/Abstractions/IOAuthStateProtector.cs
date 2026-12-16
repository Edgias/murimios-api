namespace EdgIQ.MurimiOS.Application.Common.Abstractions;

/// <summary>
/// Protects the OAuth <c>state</c> value. The state carries everything the callback needs (tenant, connection,
/// PKCE verifier), is authenticated and encrypted, and expires, so no server-side state table is needed.
/// </summary>
public interface IOAuthStateProtector
{
    TimeSpan Lifetime { get; }
    string Protect(OAuthState state);
    /// <summary>Returns null when the value is tampered with, malformed or expired.</summary>
    OAuthState? Unprotect(string protectedState);
}

public sealed record OAuthState(Guid TenantId, Guid ConnectionId, string CodeVerifier, string Nonce, DateTimeOffset IssuedAt);
