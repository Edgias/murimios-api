# Authentication

MurimiOS is its own identity provider (owner decision, 14 December 2026). Accounts use
ASP.NET Core Identity on PostgreSQL. This page describes the design and the token flow
the PWA (`murimios-app`) must follow. Task 17 built it; the PWA changes are a separate task.

## Design decisions

### Token format: the framework's opaque bearer tokens

Sign-in returns the access and refresh tokens of ASP.NET Core's `BearerToken` handler
(the format `MapIdentityApi` uses), not JWTs. They are encrypted and authenticated with
Data Protection, so MurimiOS writes no cryptography and manages no signing keys.

- **Several API instances:** every instance reads every token because they share the Data
  Protection key ring (`Storage:DataProtectionKeyRoot`, application name `MurimiOS`), which
  the API and Worker already share for notification payloads.
- **Worker:** the Worker never receives user tokens, so it needs nothing new.
- **MFA:** the access token carries `amr` values (`pwd`, plus `otp` and `mfa` after an
  authenticator code, or `rcode` and `mfa` after a recovery code). The existing
  `IdentitySecurityMiddleware` accepts `mfa` and `otp` for writes, unchanged.
- **Session revocation:** each sign-in creates a row in `identity.sessions`; its id is the
  token's `sid` claim. Refresh checks that row. Revoking a tenant session through
  `POST /api/v1/security/sessions/{id}/revoke` (or a device) revokes the matching account
  session, and the middleware also refuses access tokens whose account session has ended.
- **Public API credentials** are a separate mechanism under `/api/public/v1` and are unchanged.

We did not use `MapIdentityApi` itself: its routes cannot add the session row, the `sid`
and `amr` claims, sign-out, or revocation-aware refresh. The endpoints call `UserManager`
directly and reuse the framework's token protectors.

An external OIDC authority (`Authentication:Authority`) stays optional for enterprise
customers later. When it is set, three-part JWTs go to the `JwtBearer` scheme and
everything else to MurimiOS's own scheme. No external provider is built.

### Where users live

Users are global: one person can belong to several tenants through
`TenantMembership.ExternalSubject`, which holds the account id (a GUID string, the `sub`
claim). The tables are in the `identity` schema of the control database, through a
dedicated `AccountIdentityDbContext` with its own migration history
(`identity.__ef_migrations_history`). `PlatformDbContext` was not reused because it
requires a tenant for every save and its migration history is frozen.

The identity tables have no `tenant_id` and no row-level security. The runtime role
`murimios_app` can read and write them (granted by the migration and by
`docker/postgres/init/10-app-role.sql`); only the API uses them. The Worker does not.

Account-level records that live in tenant-owned tables (security events for sign-in and
lockout, confirmation and reset emails) are written under a reserved tenant id,
`00000000-0000-0000-0000-00000000a001` (`AccountTenant.Id`), in the control database.
The API refuses that id as a tenant selection.

## Endpoints

All under `/api/v1/auth`. None needs `X-Tenant-Id`.

| Route | Auth | Purpose |
| --- | --- | --- |
| `POST /register` | none | `{email, password, displayName}`. Always `202`, so it does not reveal registered addresses. Sends a confirmation email. |
| `POST /confirm-email` | none | `{token}` from the emailed link. |
| `POST /confirm-email/resend` | none | `{email}`. Always `202`. |
| `POST /sign-in` | none | `{email, password, twoFactorCode?, recoveryCode?}`. Returns tokens. |
| `POST /refresh` | none | `{refreshToken}`. Returns new tokens; the old refresh token stops working. |
| `POST /sign-out` | bearer | Ends this session. `204`. |
| `POST /password/forgot` | none | `{email}`. Always `202`. Sends a reset email. |
| `POST /password/reset` | none | `{token, newPassword}`. Also confirms the address. Ends all sessions. |
| `POST /password/change` | bearer | `{currentPassword, newPassword}`. Ends all sessions. |
| `GET /mfa` | bearer | Whether TOTP is on, recovery codes left, whether a reset is required. |
| `POST /mfa/totp` | bearer | Starts enrolment: `{sharedKey, authenticatorUri}` for a QR code. |
| `POST /mfa/totp/verify` | bearer | `{code}`. Turns TOTP on and returns 10 recovery codes once. |
| `POST /mfa/recovery-codes` | bearer | `{code}`. Replaces the recovery codes. |
| `POST /tenant-owner-invitations` | operator + MFA | `{tenantId, email, displayName}`. See below. |

Errors are JSON `{code, message}` (and `errors` for password rules). Sign-in codes:
`invalid_credentials`, `locked_out` (401), `mfa_code_required`, `mfa_code_invalid` (401),
`email_not_confirmed`, `password_reset_required` (403). Refresh codes: `refresh_invalid`,
`refresh_expired`, `session_revoked` (401).

## Token flow for the PWA

1. **Sign in** with email and password. If the answer is `401 mfa_code_required`, ask for
   the authenticator code (or a recovery code) and send the same request with
   `twoFactorCode` (or `recoveryCode`).
2. Store the response:

   ```json
   {
     "tokenType": "Bearer",
     "accessToken": "…",
     "expiresIn": 900,
     "refreshToken": "…",
     "refreshTokenExpiresAt": "2026-12-29T20:00:00+00:00",
     "sessionId": "…",
     "mfaSatisfied": true
   }
   ```

   Keep the refresh token out of anything readable by other origins. Treat both tokens as
   opaque strings; do not parse them.
3. **Call the API** with `Authorization: Bearer <accessToken>` and `X-Tenant-Id: <tenant>`.
   `GET /api/v1/access/me` lists what the user may do in that tenant. A `403
   membership_required` means the user has no membership there.
4. **Refresh** shortly before `expiresIn` runs out, or after a `401` from an API call.
   Replace both stored tokens with the response. Send each refresh token once only:
   reusing an old refresh token is treated as theft and ends the session. Make sure two
   tabs do not refresh at the same time (for example with a lock in shared storage).
5. On `401 session_revoked`, `refresh_expired` or `refresh_invalid`, clear the tokens and
   go to sign-in. A session lasts at most `Authentication:Identity:SessionDays` (14) from
   sign-in; refreshing does not extend it.
6. **Writes need MFA.** If `mfaSatisfied` is false, writes return `403 mfa_required`. Offer
   TOTP enrolment: `POST /mfa/totp`, show `authenticatorUri` as a QR code, then
   `POST /mfa/totp/verify` with a code and show the recovery codes once. Turning TOTP on
   stops existing sessions from refreshing, so sign in again with a code.
7. **Sign out** with `POST /api/v1/auth/sign-out`, then clear the tokens.

Emailed links point at the PWA (`Notifications:Links`, defaults below) with the token in
the URL fragment, so it never reaches a server log. The PWA reads `#token=…` and posts it.

| Link | Default path | PWA calls |
| --- | --- | --- |
| Confirm email | `/account/confirm-email#token={token}` | `POST /confirm-email` |
| Reset password | `/account/reset-password#token={token}` | `POST /password/reset` |
| Owner invitation | `/account/accept-invitation#token={token}` | `POST /password/reset` (sets the first password) |
| Invitation for an existing account | `/account/sign-in` | sign-in |

## First owner of a new tenant

1. A platform operator provisions the tenant: `POST /api/v1/saas/account` with the new
   tenant's `X-Tenant-Id`.
2. The operator calls `POST /api/v1/auth/tenant-owner-invitations`. MurimiOS creates the
   account if the address is new (with no password), an active `Owner` membership keyed
   by the account id, and an invitation email through the notification channel. If the
   tenant already has an active owner, the answer is `409 tenant_has_owner`; that owner
   invites everyone else through `/api/v1/access/memberships`.
3. The owner opens the link, sets a password (which confirms the address), signs in and
   enrols TOTP.

Platform operators are confirmed accounts whose address is in
`Authentication:Identity:PlatformOperatorEmails` (or that have a `platform_operator=true`
user claim). Without a membership in a tenant, an operator gets only `saas.manage` there,
enough for the control plane and nothing else. Operator writes need MFA like any other.

## Recovery

A verified recovery case (`POST /api/public/v1/security/recovery/verify`) revokes every
session, removes the authenticator and recovery codes, and marks the account as needing a
password reset. Sign-in returns `403 password_reset_required` until the user completes
"forgot password"; afterwards they enrol TOTP again.

## Configuration

`Authentication:Identity`, with production-safe defaults:

| Setting | Default | Production rule |
| --- | --- | --- |
| `PasswordRequiredLength` | 12 | at least 12 |
| `PasswordRequiredUniqueChars` | 4 | |
| `PasswordRequireDigit`, `…Lowercase`, `…Uppercase`, `…NonAlphanumeric` | false | length over composition rules |
| `LockoutMaxFailedAttempts` | 5 | at most 10 |
| `LockoutMinutes` | 15 | |
| `AccessTokenMinutes` | 15 | 1-60 |
| `SessionDays` | 14 | 1-90 |
| `EmailTokenHours` | 24 | 1-168 |
| `RequireConfirmedEmail` | true | must be true |
| `AuthenticatorIssuer` | MurimiOS | |
| `PlatformOperatorEmails` | empty | |

Production startup also fails without an HTTPS `Notifications:Links:BaseUrl`, without
`Authentication:Security:RequireMfaForWrites`, or with an external `Authentication:Authority`
that is not HTTPS with an audience. Email goes through the task 14 channel, so production
needs SMTP (task 22). Apply both migrations on deploy:

```bash
dotnet ef database update --project src/Infrastructure --startup-project src/API --context PlatformDbContext
dotnet ef database update --project src/Infrastructure --startup-project src/API --context AccountIdentityDbContext
```

## Events

Account events go to `security.events` under the account tenant: `AccountRegistered`,
`EmailConfirmed`, `SignInSucceeded`, `SignInFailed`, `AccountLockedOut`, `MfaChallenged`,
`MfaFailed`, `MfaEnabled`, `MfaEnrolmentFailed`, `RecoveryCodesRegenerated`,
`PasswordResetRequested`, `PasswordReset`, `PasswordChanged`, `PasswordChangeFailed`,
`SignedOut`, `RefreshRejected`, `RefreshTokenReused`. Tenant-side events
(`SessionStarted`, `SessionRevoked`, `RecoveryCompleted`, `TenantOwnerInvited`) stay in the
tenant. No event, log line or outbox payload holds a token, password or link.

Passkeys are not included: the framework's passkey support is built around cookie-based
Razor and Blazor flows, not token APIs. Enterprise OIDC is deferred.
