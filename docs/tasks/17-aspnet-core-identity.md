# 17. ASP.NET Core Identity

Size: L. Migration: yes. Depends on: 14 (email delivery), 05.

Owner decision, 14 December 2026: the identity provider is ASP.NET Core
Identity, hosted by MurimiOS itself.

## Goal

Users can register, sign in, use multi-factor authentication and recover their
account against MurimiOS's own user store, and the PWA can obtain and refresh
tokens that the existing API authorisation accepts. The development tenant
header stops being the only way in.

## Context

- Today `src/API/Program.cs` configures JwtBearer against an external
  `Authentication:Authority` and fails closed in production when it is missing.
  In Development a header-based handler
  (`src/API/Infrastructure/Access/DevelopmentHeaderAuthenticationHandler.cs`)
  stands in. There is no user store, no password handling and no token issuer.
- Already built and provider-neutral, to be kept and fed by Identity:
  - `TenantMembership` keyed by an external subject string.
  - `src/API/Infrastructure/Tenancy/IdentitySecurityMiddleware.cs`: sessions,
    devices, security events, and write requests requiring an accepted value in
    the `amr` claim (`Authentication:Security`).
  - `src/Application/IdentitySecurity`: recovery cases. `VerifyRecovery` revokes
    sessions and emits `Identity.RecoveryVerified` for "the selected identity
    provider adapter" to complete. That adapter is this task.
- ASP.NET Core Identity ships ready-made API endpoints (`MapIdentityApi`) that
  issue opaque Data Protection tokens, and separately supports passkeys. Check
  the current .NET 11 documentation before choosing; do not rely on memory.

## Decisions to make and record in the PR

1. Token format. Either the built-in Identity bearer tokens or JWTs issued by
   MurimiOS. The choice must work with: several API instances behind a load
   balancer (shared Data Protection keys already exist), the Worker, the
   `amr`-based MFA check, session revocation, and the public API credentials
   that are a separate mechanism and must keep working. Prefer the option that
   needs the least custom cryptography.
2. Where users live. Users are global (one person can belong to several
   tenants through `TenantMembership`); the user tables are not tenant-owned
   and live in the control database. State how row-level security treats them
   and which role may read them.

## Requirements

1. User store on PostgreSQL through EF Core in its own schema, using Identity's
   stores. The Identity model may share `PlatformDbContext` or use a dedicated
   context; either way migrations follow the repository rules.
2. Endpoints under `/api/v1/auth`: register, confirm email, sign in, refresh,
   sign out, forgot and reset password, change password, enrol and verify TOTP,
   recovery codes. Passkeys are optional; include them only if the framework
   support is straightforward.
3. Sign-in produces the claims the rest of the system expects: a stable subject
   that matches `TenantMembership`, and `amr` reflecting whether a second factor
   was used.
4. Email confirmation and password reset are sent through the notification
   channel from task 14. No raw tokens in logs or audit records.
5. Lockout, password policy and token lifetimes are configuration with safe
   defaults. Sign-in, failure, lockout and MFA events are written to the
   existing security-event log.
6. Recovery: `Identity.RecoveryVerified` triggers a password reset requirement
   and MFA re-enrolment for that user.
7. Session revocation through the existing endpoints invalidates the user's
   refresh ability immediately.
8. The development header scheme remains available only in Development, as now.
   Production startup still fails closed on missing or unsafe configuration.
9. First user of a newly provisioned tenant: define how they are invited and
   bound to the tenant (reuse the SaaS provisioning flow in
   `src/Application/SaasControlPlane/ProvisionAccount`).

## Tests

- Functional tests for each endpoint using the in-memory host: happy path,
  wrong password, lockout, unconfirmed email, expired refresh, revoked session.
- MFA: a write request without a second factor is refused; with TOTP it passes.
- Tenant isolation: a user with membership in tenant A cannot act in tenant B.
- Database cases for the new tables and grants.

## Scope limits

- No social or enterprise single sign-on. Keep the design open to adding
  external OIDC providers later for enterprise customers, but do not build it.
- No changes to the public API credential mechanism.
- The PWA changes are a separate task in `murimios-app`; document the token
  flow the PWA must follow in `docs/authentication.md`.

## Acceptance criteria

- A fresh database plus the API can register a user, confirm, sign in, enrol
  TOTP and perform an authorised write without the development header.
- OpenAPI baseline diff contains only the new auth routes.
- Gap audit "SaaS/identity" row and `status.json` D025 updated; README
  authentication paragraph rewritten.
