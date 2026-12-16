using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Identity.Accounts;
using AccountUser = global::EdgIQ.MurimiOS.Application.Common.Authentication.AccountUser;

/// <summary>
/// <see cref="IAccountService"/> on ASP.NET Core Identity's <see cref="UserManager{TUser}"/>. Tokens are
/// the framework's opaque bearer tokens (<see cref="BearerTokenOptions"/>), protected with the shared
/// Data Protection key ring, so every API instance can read them and no signing keys are managed here.
/// </summary>
public sealed class AccountService(
    UserManager<MurimiUser> users,
    AccountIdentityDbContext db,
    IOptionsMonitor<BearerTokenOptions> bearerOptions,
    IOptions<AccountIdentityOptions> identityOptions,
    IOptions<DataProtectionTokenProviderOptions> linkTokenOptions,
    TimeProvider clock) : IAccountService
{
    public const string BearerScheme = "Identity.Bearer";
    private const string RefreshGenerationClaim = "refresh_generation";
    private const string SecurityStampClaim = "security_stamp";
    private readonly AccountIdentityOptions options = identityOptions.Value;

    public async Task<AccountRegistrationResult> RegisterAsync(string email, string password, string displayName, CancellationToken cancellationToken)
    {
        string normalized = NormalizeEmail(email);
        if (normalized.Length == 0) return new(AccountOperationResult.Failure("email_invalid", "A valid email address is required."), null);
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > 200)
            return new(AccountOperationResult.Failure("display_name_invalid", "A display name of 1-200 characters is required."), null);
        MurimiUser? existing = await users.FindByEmailAsync(normalized);
        if (existing is not null)
        {
            // Do not reveal that the address is registered. An unconfirmed owner gets a fresh confirmation link.
            return new(AccountOperationResult.Success(), existing.EmailConfirmed ? null : await ConfirmationLinkAsync(existing));
        }
        var user = new MurimiUser
        {
            Id = Guid.CreateVersion7(), UserName = normalized, Email = normalized, DisplayName = displayName.Trim(),
            CreatedAt = clock.GetUtcNow(), LockoutEnabled = true
        };
        IdentityResult created = await users.CreateAsync(user, password ?? string.Empty);
        if (!created.Succeeded) return new(Failure("registration_invalid", created), null);
        return new(AccountOperationResult.Success(user.Subject), await ConfirmationLinkAsync(user));
    }

    public async Task<AccountOperationResult> ConfirmEmailAsync(string linkToken, CancellationToken cancellationToken)
    {
        if (!TryReadLink(linkToken, out Guid userId, out string token)) return AccountOperationResult.Failure("token_invalid", "The confirmation link is invalid or has expired.");
        MurimiUser? user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AccountOperationResult.Failure("token_invalid", "The confirmation link is invalid or has expired.");
        if (user.EmailConfirmed) return AccountOperationResult.Success(user.Subject);
        IdentityResult result = await users.ConfirmEmailAsync(user, token);
        return result.Succeeded ? AccountOperationResult.Success(user.Subject)
            : AccountOperationResult.Failure("token_invalid", "The confirmation link is invalid or has expired.");
    }

    public async Task<AccountLink?> CreateEmailConfirmationLinkAsync(string email, CancellationToken cancellationToken)
    {
        MurimiUser? user = await users.FindByEmailAsync(NormalizeEmail(email));
        return user is null || user.EmailConfirmed ? null : await ConfirmationLinkAsync(user);
    }

    public async Task<AccountSignInResult> SignInAsync(AccountSignInRequest request, CancellationToken cancellationToken)
    {
        MurimiUser? user = await users.FindByEmailAsync(NormalizeEmail(request.Email));
        if (user is null)
        {
            // Spend roughly the same time as a real password check so response time does not reveal accounts.
            users.PasswordHasher.HashPassword(new MurimiUser(), request.Password ?? string.Empty);
            return new(AccountSignInStatus.InvalidCredentials, null, null);
        }
        if (await users.IsLockedOutAsync(user)) return new(AccountSignInStatus.LockedOut, user.Subject, null);
        if (!await users.CheckPasswordAsync(user, request.Password ?? string.Empty))
            return await FailedAttemptAsync(user, AccountSignInStatus.InvalidCredentials);
        if (options.RequireConfirmedEmail && !user.EmailConfirmed) return new(AccountSignInStatus.EmailNotConfirmed, user.Subject, null);
        if (user.PasswordResetRequired) return new(AccountSignInStatus.PasswordResetRequired, user.Subject, null);

        var methods = new List<string> { "pwd" };
        if (user.TwoFactorEnabled)
        {
            if (!string.IsNullOrWhiteSpace(request.TwoFactorCode))
            {
                string code = request.TwoFactorCode.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
                if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
                    return await FailedAttemptAsync(user, AccountSignInStatus.InvalidTwoFactorCode);
                methods.Add("otp");
            }
            else if (!string.IsNullOrWhiteSpace(request.RecoveryCode))
            {
                if (!(await users.RedeemTwoFactorRecoveryCodeAsync(user, request.RecoveryCode.Replace(" ", "", StringComparison.Ordinal))).Succeeded)
                    return await FailedAttemptAsync(user, AccountSignInStatus.InvalidTwoFactorCode);
                methods.Add("rcode");
            }
            else return new(AccountSignInStatus.TwoFactorRequired, user.Subject, null);
            methods.Add("mfa");
        }
        await users.ResetAccessFailedCountAsync(user);

        DateTimeOffset now = clock.GetUtcNow();
        Guid sessionId = Guid.CreateVersion7();
        var session = new AccountSession(sessionId, user.Id, SessionKeyHash(sessionId), now, now.AddDays(options.SessionDays),
            methods.Contains("mfa"), string.Join(' ', methods), request.RemoteAddressHash, request.UserAgentHash);
        db.AccountSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
        return new(AccountSignInStatus.Succeeded, user.Subject, await IssueAsync(user, session, now));
    }

    public async Task<AccountRefreshResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return new(AccountRefreshStatus.Invalid, null, null, null);
        AuthenticationTicket? ticket = Bearer().RefreshTokenProtector.Unprotect(refreshToken);
        DateTimeOffset now = clock.GetUtcNow();
        if (ticket is null) return new(AccountRefreshStatus.Invalid, null, null, null);
        string? subject = ticket.Principal.FindFirst(AccountClaimTypes.Subject)?.Value;
        Guid.TryParse(ticket.Principal.FindFirst(AccountClaimTypes.SessionId)?.Value, out Guid sessionId);
        if (ticket.Properties.ExpiresUtc is not { } expires || expires <= now) return new(AccountRefreshStatus.Expired, subject, sessionId, null);
        if (!Guid.TryParse(subject, out Guid userId) || sessionId == Guid.Empty
            || !int.TryParse(ticket.Principal.FindFirst(RefreshGenerationClaim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int generation))
            return new(AccountRefreshStatus.Invalid, null, null, null);

        AccountSession? session = await db.AccountSessions.SingleOrDefaultAsync(x => x.Id == sessionId && x.UserId == userId, cancellationToken);
        if (session is null || session.RevokedAt is not null) return new(AccountRefreshStatus.SessionRevoked, subject, sessionId, null);
        if (session.ExpiresAt <= now) return new(AccountRefreshStatus.Expired, subject, sessionId, null);
        MurimiUser? user = await users.FindByIdAsync(subject!);
        if (generation != session.RefreshGeneration)
        {
            // A refresh token was used twice: treat the session as stolen and end it.
            session.Revoke(now, "refresh-token-reuse");
            await db.SaveChangesAsync(cancellationToken);
            return new(AccountRefreshStatus.ReuseDetected, subject, sessionId, null);
        }
        if (user is null || user.PasswordResetRequired || await users.IsLockedOutAsync(user)
            || !string.Equals(ticket.Principal.FindFirst(SecurityStampClaim)?.Value, user.SecurityStamp, StringComparison.Ordinal))
        {
            session.Revoke(now, "account-changed");
            await db.SaveChangesAsync(cancellationToken);
            return new(AccountRefreshStatus.SessionRevoked, subject, sessionId, null);
        }
        session.Refreshed(now);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return new(AccountRefreshStatus.ReuseDetected, subject, sessionId, null); }
        return new(AccountRefreshStatus.Succeeded, subject, sessionId, await IssueAsync(user, session, now));
    }

    public async Task<bool> SignOutAsync(string subject, string sessionId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(subject, out Guid userId) || !Guid.TryParse(sessionId, out Guid id)) return false;
        AccountSession? session = await db.AccountSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, cancellationToken);
        if (session is null || !session.Revoke(clock.GetUtcNow(), "signed-out")) return false;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<AccountLink?> CreatePasswordResetLinkAsync(string email, CancellationToken cancellationToken)
    {
        MurimiUser? user = await users.FindByEmailAsync(NormalizeEmail(email));
        // Invited accounts have no password and an unconfirmed address; the reset link is how they set one.
        if (user is null || (!user.EmailConfirmed && await users.HasPasswordAsync(user))) return null;
        return Link(user, await users.GeneratePasswordResetTokenAsync(user));
    }

    public async Task<AccountOperationResult> ResetPasswordAsync(string linkToken, string newPassword, CancellationToken cancellationToken)
    {
        const string invalid = "The reset link is invalid or has expired.";
        if (!TryReadLink(linkToken, out Guid userId, out string token)) return AccountOperationResult.Failure("token_invalid", invalid);
        MurimiUser? user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return AccountOperationResult.Failure("token_invalid", invalid);
        IdentityResult result = await users.ResetPasswordAsync(user, token, newPassword ?? string.Empty);
        if (!result.Succeeded)
            return result.Errors.Any(x => x.Code == "InvalidToken") ? AccountOperationResult.Failure("token_invalid", invalid) : Failure("password_invalid", result);
        // The link was delivered to the mailbox, so it proves the address as well.
        user.EmailConfirmed = true;
        user.PasswordResetRequired = false;
        await users.UpdateAsync(user);
        await RevokeAllAsync(user.Id, "password-reset", cancellationToken);
        return AccountOperationResult.Success(user.Subject);
    }

    public async Task<AccountOperationResult> ChangePasswordAsync(string subject, string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        if (user is null) return AccountOperationResult.Failure("account_not_found", "The account no longer exists.");
        IdentityResult result = await users.ChangePasswordAsync(user, currentPassword ?? string.Empty, newPassword ?? string.Empty);
        if (!result.Succeeded)
            return result.Errors.Any(x => x.Code == "PasswordMismatch")
                ? AccountOperationResult.Failure("current_password_invalid", "The current password is incorrect.")
                : Failure("password_invalid", result);
        await RevokeAllAsync(user.Id, "password-changed", cancellationToken);
        return AccountOperationResult.Success(user.Subject);
    }

    public async Task<AccountMfaStatus?> GetMfaStatusAsync(string subject, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        if (user is null) return null;
        return new(user.TwoFactorEnabled, await users.GetAuthenticatorKeyAsync(user) is not null,
            await users.CountRecoveryCodesAsync(user), user.PasswordResetRequired);
    }

    public async Task<AccountTotpEnrolment?> BeginTotpEnrolmentAsync(string subject, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        if (user is null) return null;
        // A new key each time; enabling happens only after a code from it is verified.
        if (!user.TwoFactorEnabled) await users.ResetAuthenticatorKeyAsync(user);
        string? key = await users.GetAuthenticatorKeyAsync(user);
        if (key is null || user.TwoFactorEnabled) return null;
        string issuer = Uri.EscapeDataString(options.AuthenticatorIssuer);
        string uri = $"otpauth://totp/{issuer}:{Uri.EscapeDataString(user.Email ?? user.Subject)}?secret={key}&issuer={issuer}&digits=6";
        return new(key, uri);
    }

    public async Task<AccountRecoveryCodesResult> VerifyTotpEnrolmentAsync(string subject, string code, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        if (user is null) return new(false, "account_not_found", []);
        if (user.TwoFactorEnabled) return new(false, "mfa_already_enabled", []);
        if (await users.GetAuthenticatorKeyAsync(user) is null) return new(false, "mfa_enrolment_not_started", []);
        if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Clean(code)))
            return new(false, "mfa_code_invalid", []);
        await users.SetTwoFactorEnabledAsync(user, true);
        IEnumerable<string>? codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        return new(true, null, codes?.ToArray() ?? []);
    }

    public async Task<AccountRecoveryCodesResult> RegenerateRecoveryCodesAsync(string subject, string code, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        if (user is null) return new(false, "account_not_found", []);
        if (!user.TwoFactorEnabled) return new(false, "mfa_not_enabled", []);
        if (!await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Clean(code)))
            return new(false, "mfa_code_invalid", []);
        IEnumerable<string>? codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        return new(true, null, codes?.ToArray() ?? []);
    }

    public async Task<bool> IsSessionActiveAsync(string sessionKeyHash, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        return await db.AccountSessions.AsNoTracking().AnyAsync(x => x.SessionKeyHash == sessionKeyHash && x.RevokedAt == null && x.ExpiresAt > now, cancellationToken);
    }

    public async Task<int> RevokeSessionsAsync(IReadOnlyCollection<string> sessionKeyHashes, string reason, CancellationToken cancellationToken)
    {
        string[] hashes = sessionKeyHashes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().ToLowerInvariant()).Distinct().ToArray();
        if (hashes.Length == 0) return 0;
        DateTimeOffset now = clock.GetUtcNow();
        AccountSession[] sessions = await db.AccountSessions.Where(x => hashes.Contains(x.SessionKeyHash) && x.RevokedAt == null).ToArrayAsync(cancellationToken);
        int revoked = sessions.Count(x => x.Revoke(now, reason));
        if (revoked > 0) await db.SaveChangesAsync(cancellationToken);
        return revoked;
    }

    public async Task<bool> RequireRecoveryAsync(string subject, string reason, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        if (user is null) return false;
        user.PasswordResetRequired = true;
        await users.UpdateAsync(user);
        await users.SetTwoFactorEnabledAsync(user, false);
        await users.RemoveAuthenticationTokenAsync(user, "[AspNetUserStore]", "AuthenticatorKey");
        await users.RemoveAuthenticationTokenAsync(user, "[AspNetUserStore]", "RecoveryCodes");
        await users.UpdateSecurityStampAsync(user);
        await RevokeAllAsync(user.Id, reason, cancellationToken);
        return true;
    }

    public async Task<AccountInvitation> InviteAsync(string email, string displayName, CancellationToken cancellationToken)
    {
        string normalized = NormalizeEmail(email);
        if (normalized.Length == 0) throw new ArgumentException("A valid email address is required.", nameof(email));
        MurimiUser? user = await users.FindByEmailAsync(normalized);
        bool created = false;
        if (user is null)
        {
            user = new MurimiUser
            {
                Id = Guid.CreateVersion7(), UserName = normalized, Email = normalized,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalized : displayName.Trim(),
                CreatedAt = clock.GetUtcNow(), LockoutEnabled = true
            };
            IdentityResult result = await users.CreateAsync(user);
            if (!result.Succeeded) throw new ArgumentException(string.Join(" ", result.Errors.Select(x => x.Description)));
            created = true;
        }
        AccountLink? link = await users.HasPasswordAsync(user) ? null : Link(user, await users.GeneratePasswordResetTokenAsync(user));
        return new(ToAccount(user), created, link);
    }

    public async Task<AccountUser?> FindAsync(string subject, CancellationToken cancellationToken)
    {
        MurimiUser? user = await FindBySubjectAsync(subject);
        return user is null ? null : ToAccount(user);
    }

    public static string SessionKeyHash(Guid sessionId) => Hash(sessionId.ToString("N"));

    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private async Task<AccountTokens> IssueAsync(MurimiUser user, AccountSession session, DateTimeOffset now)
    {
        BearerTokenOptions bearer = Bearer();
        string sid = session.Id.ToString("N");
        var claims = new List<Claim>
        {
            new(AccountClaimTypes.Subject, user.Subject),
            new(ClaimTypes.NameIdentifier, user.Subject),
            new(ClaimTypes.Name, user.DisplayName),
            new(AccountClaimTypes.Email, user.Email ?? string.Empty),
            new(AccountClaimTypes.SessionId, sid),
            new(AccountClaimTypes.AuthenticationMethod, AccountClaimTypes.PasswordMethod),
            new(AccountClaimTypes.AuthenticationTime, session.CreatedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
            // The session's absolute expiry, which IdentitySecurityMiddleware records for the tenant session.
            new(AccountClaimTypes.SessionExpiry, session.ExpiresAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
        };
        claims.AddRange(session.AuthenticationMethods.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => new Claim(AccountClaimTypes.AuthenticationMethods, x)));
        if (user.EmailConfirmed && options.PlatformOperatorEmails.Any(x => string.Equals(NormalizeEmail(x), user.Email, StringComparison.Ordinal)))
            claims.Add(new Claim(AccountClaimTypes.PlatformOperator, "true"));
        foreach (Claim claim in await users.GetClaimsAsync(user))
            if (claim.Type == AccountClaimTypes.PlatformOperator && claim.Value == "true" && !claims.Any(x => x.Type == claim.Type)) claims.Add(claim);

        DateTimeOffset accessExpires = now.AddMinutes(options.AccessTokenMinutes);
        if (accessExpires > session.ExpiresAt) accessExpires = session.ExpiresAt;
        var access = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, BearerScheme, ClaimTypes.Name, ClaimTypes.Role)),
            new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = accessExpires }, $"{BearerScheme}:AccessToken");
        var refresh = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(AccountClaimTypes.Subject, user.Subject),
                new Claim(AccountClaimTypes.SessionId, sid),
                new Claim(RefreshGenerationClaim, session.RefreshGeneration.ToString(CultureInfo.InvariantCulture)),
                new Claim(SecurityStampClaim, user.SecurityStamp ?? string.Empty)
            ], BearerScheme)),
            new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = session.ExpiresAt }, $"{BearerScheme}:RefreshToken");
        return new AccountTokens("Bearer", bearer.BearerTokenProtector.Protect(access), (int)Math.Max(1, (accessExpires - now).TotalSeconds),
            bearer.RefreshTokenProtector.Protect(refresh), session.ExpiresAt, session.Id, session.MfaSatisfied);
    }

    private async Task<MurimiUser?> FindBySubjectAsync(string? subject) =>
        Guid.TryParse(subject, out Guid id) ? await users.FindByIdAsync(id.ToString()) : null;

    private BearerTokenOptions Bearer() => bearerOptions.Get(BearerScheme);

    private async Task RevokeAllAsync(Guid userId, string reason, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        AccountSession[] sessions = await db.AccountSessions.Where(x => x.UserId == userId && x.RevokedAt == null).ToArrayAsync(cancellationToken);
        if (sessions.Count(x => x.Revoke(now, reason)) > 0) await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<AccountSignInResult> FailedAttemptAsync(MurimiUser user, AccountSignInStatus status)
    {
        await users.AccessFailedAsync(user);
        bool locked = await users.IsLockedOutAsync(user);
        return new(locked ? AccountSignInStatus.LockedOut : status, user.Subject, null, locked);
    }

    private async Task<AccountLink> ConfirmationLinkAsync(MurimiUser user) => Link(user, await users.GenerateEmailConfirmationTokenAsync(user));

    private AccountLink Link(MurimiUser user, string token) => new(ToAccount(user),
        user.Id.ToString("N") + "." + WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)),
        clock.GetUtcNow().Add(linkTokenOptions.Value.TokenLifespan));

    private static bool TryReadLink(string? value, out Guid userId, out string token)
    {
        userId = Guid.Empty; token = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096) return false;
        int dot = value.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || !Guid.TryParseExact(value[..dot], "N", out userId)) return false;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(value[(dot + 1)..])); }
        catch (FormatException) { return false; }
        return token.Length > 0;
    }

    private static AccountUser ToAccount(MurimiUser user) => new(user.Subject, user.Email ?? string.Empty, user.DisplayName, user.EmailConfirmed);

    private static AccountOperationResult Failure(string code, IdentityResult result) =>
        AccountOperationResult.Failure(code, result.Errors.Select(x => x.Description).ToArray());

    private static string Clean(string? code) => (code ?? string.Empty).Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);

    private static string NormalizeEmail(string? email)
    {
        string value = email?.Trim().ToLowerInvariant() ?? string.Empty;
        return value.Length is > 3 and <= 256 && value.Contains('@', StringComparison.Ordinal) ? value : string.Empty;
    }
}
