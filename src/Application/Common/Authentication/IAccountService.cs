namespace EdgIQ.MurimiOS.Application.Common.Authentication;

/// <summary>
/// MurimiOS's own user store (ASP.NET Core Identity, implemented in Infrastructure). Users are global:
/// one account can belong to several tenants through <c>TenantMembership.ExternalSubject</c>, which holds
/// <see cref="AccountUser.Subject"/>. Methods never log or return raw secrets except the link tokens
/// that the caller must put in an email and nowhere else.
/// </summary>
public interface IAccountService
{
    Task<AccountRegistrationResult> RegisterAsync(string email, string password, string displayName, CancellationToken cancellationToken);
    Task<AccountOperationResult> ConfirmEmailAsync(string linkToken, CancellationToken cancellationToken);
    /// <summary>A new confirmation link token for an unconfirmed account, or null when there is nothing to send.</summary>
    Task<AccountLink?> CreateEmailConfirmationLinkAsync(string email, CancellationToken cancellationToken);
    Task<AccountSignInResult> SignInAsync(AccountSignInRequest request, CancellationToken cancellationToken);
    Task<AccountRefreshResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken);
    /// <summary>Ends one account session; refresh fails from then on.</summary>
    Task<bool> SignOutAsync(string subject, string sessionId, CancellationToken cancellationToken);
    /// <summary>A password reset link token for a confirmed or invited account, or null when there is nothing to send.</summary>
    Task<AccountLink?> CreatePasswordResetLinkAsync(string email, CancellationToken cancellationToken);
    Task<AccountOperationResult> ResetPasswordAsync(string linkToken, string newPassword, CancellationToken cancellationToken);
    Task<AccountOperationResult> ChangePasswordAsync(string subject, string currentPassword, string newPassword, CancellationToken cancellationToken);
    Task<AccountMfaStatus?> GetMfaStatusAsync(string subject, CancellationToken cancellationToken);
    Task<AccountTotpEnrolment?> BeginTotpEnrolmentAsync(string subject, CancellationToken cancellationToken);
    Task<AccountRecoveryCodesResult> VerifyTotpEnrolmentAsync(string subject, string code, CancellationToken cancellationToken);
    Task<AccountRecoveryCodesResult> RegenerateRecoveryCodesAsync(string subject, string code, CancellationToken cancellationToken);
    /// <summary>True while the account session with this session-key hash is neither revoked nor expired.</summary>
    Task<bool> IsSessionActiveAsync(string sessionKeyHash, CancellationToken cancellationToken);
    /// <summary>Revokes account sessions whose session-key hash (SHA-256 of the <c>sid</c> claim) matches.</summary>
    Task<int> RevokeSessionsAsync(IReadOnlyCollection<string> sessionKeyHashes, string reason, CancellationToken cancellationToken);
    /// <summary>
    /// Completes a verified account recovery: revokes every session, removes the authenticator and recovery
    /// codes, and requires a password reset before the next sign-in.
    /// </summary>
    Task<bool> RequireRecoveryAsync(string subject, string reason, CancellationToken cancellationToken);
    /// <summary>Finds or creates an account for an invited person. New accounts have no password yet.</summary>
    Task<AccountInvitation> InviteAsync(string email, string displayName, CancellationToken cancellationToken);
    Task<AccountUser?> FindAsync(string subject, CancellationToken cancellationToken);
}

public sealed record AccountUser(string Subject, string Email, string DisplayName, bool EmailConfirmed);

public sealed record AccountLink(AccountUser User, string LinkToken, DateTimeOffset ExpiresAt);

public sealed record AccountInvitation(AccountUser User, bool Created, AccountLink? SetPasswordLink);

public sealed record AccountOperationResult(bool Succeeded, string? Subject, string? ErrorCode, IReadOnlyList<string> Errors)
{
    public static AccountOperationResult Success(string? subject = null) => new(true, subject, null, []);
    public static AccountOperationResult Failure(string code, params string[] errors) => new(false, null, code, errors);
}

public sealed record AccountRegistrationResult(AccountOperationResult Outcome, AccountLink? ConfirmationLink);

public sealed record AccountSignInRequest(string Email, string Password, string? TwoFactorCode, string? RecoveryCode,
    string? RemoteAddressHash, string? UserAgentHash);

public enum AccountSignInStatus
{
    Succeeded = 1,
    InvalidCredentials = 2,
    LockedOut = 3,
    EmailNotConfirmed = 4,
    TwoFactorRequired = 5,
    InvalidTwoFactorCode = 6,
    PasswordResetRequired = 7
}

public sealed record AccountSignInResult(AccountSignInStatus Status, string? Subject, AccountTokens? Tokens, bool LockedOutNow = false);

public enum AccountRefreshStatus
{
    Succeeded = 1,
    Invalid = 2,
    Expired = 3,
    SessionRevoked = 4,
    ReuseDetected = 5
}

public sealed record AccountRefreshResult(AccountRefreshStatus Status, string? Subject, Guid? SessionId, AccountTokens? Tokens);

/// <summary>The token response the PWA stores. Access tokens are opaque; send them as <c>Authorization: Bearer</c>.</summary>
public sealed record AccountTokens(string TokenType, string AccessToken, int ExpiresIn, string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt, Guid SessionId, bool MfaSatisfied);

public sealed record AccountMfaStatus(bool TwoFactorEnabled, bool AuthenticatorConfigured, int RecoveryCodesLeft, bool PasswordResetRequired);

public sealed record AccountTotpEnrolment(string SharedKey, string AuthenticatorUri);

public sealed record AccountRecoveryCodesResult(bool Succeeded, string? ErrorCode, IReadOnlyList<string> RecoveryCodes);
