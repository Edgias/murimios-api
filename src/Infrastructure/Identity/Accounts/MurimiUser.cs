using Microsoft.AspNetCore.Identity;

namespace EdgIQ.MurimiOS.Infrastructure.Identity.Accounts;

/// <summary>A global MurimiOS account. <see cref="IdentityUser{TKey}.Id"/> is the stable subject.</summary>
public sealed class MurimiUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Set by a verified account recovery; sign-in is refused until the password is reset.</summary>
    public bool PasswordResetRequired { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string Subject => Id.ToString();
}

/// <summary>
/// One signed-in session: the <c>sid</c> claim of every access and refresh token issued for it. Refresh
/// checks this row, so revoking it ends the session's ability to refresh immediately.
/// </summary>
public sealed class AccountSession
{
    private AccountSession() { }

    public AccountSession(Guid id, Guid userId, string sessionKeyHash, DateTimeOffset createdAt, DateTimeOffset expiresAt,
        bool mfaSatisfied, string authenticationMethods, string? remoteAddressHash, string? userAgentHash)
    {
        if (id == Guid.Empty || userId == Guid.Empty || expiresAt <= createdAt) throw new ArgumentException("Account session identity or validity is invalid.");
        Id = id; UserId = userId; SessionKeyHash = sessionKeyHash; CreatedAt = createdAt; ExpiresAt = expiresAt;
        MfaSatisfied = mfaSatisfied; AuthenticationMethods = authenticationMethods;
        RemoteAddressHash = remoteAddressHash; UserAgentHash = userAgentHash;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string SessionKeyHash { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? LastRefreshedAt { get; private set; }
    public int RefreshGeneration { get; private set; }
    public bool MfaSatisfied { get; private set; }
    public string AuthenticationMethods { get; private set; } = string.Empty;
    public string? RemoteAddressHash { get; private set; }
    public string? UserAgentHash { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevocationReason { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Refreshed(DateTimeOffset at) { RefreshGeneration++; LastRefreshedAt = at; }

    public bool Revoke(DateTimeOffset at, string reason)
    {
        if (RevokedAt is not null) return false;
        RevokedAt = at;
        RevocationReason = reason.Length > 200 ? reason[..200] : reason;
        return true;
    }
}
