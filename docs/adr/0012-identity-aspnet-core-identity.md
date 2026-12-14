# 0012. Identity: ASP.NET Core Identity hosted by MurimiOS

- Status: Accepted, implementation pending (owner decision, 14 December 2026).
  Implementation is [task 17](../tasks/17-aspnet-core-identity.md).
- Date: 2026-12-14

## Context

The API authenticates bearer tokens from an external authority configured in
`Authentication:Authority` and fails closed in production without one. In
Development a header-based handler stands in. There is no user store, password
handling or token issuer, so nobody outside development can sign in. Around
that gap, provider-neutral pieces already exist: tenant memberships keyed by an
external subject, sessions, devices, security events, a multi-factor (`amr`)
check on writes, and account-recovery cases waiting for "the selected identity
provider adapter".

Options were a hosted identity provider (Auth0, Entra ID, Cognito and similar),
a self-hosted server (Keycloak), or ASP.NET Core Identity inside MurimiOS.

## Decision

Use ASP.NET Core Identity, hosted by MurimiOS, as the user store and sign-in
mechanism:

- Users are global, not tenant-owned. One person can belong to several tenants
  through `TenantMembership`. User tables live in the control database in their
  own schema, on PostgreSQL through EF Core.
- MurimiOS handles registration, email confirmation, sign-in, refresh,
  multi-factor authentication and recovery, and issues the tokens the PWA
  ([0010](0010-client-angular-pwa.md)) uses.
- Existing provider-neutral pieces stay and are fed by Identity: memberships,
  sessions, devices, security events, the `amr` check and recovery cases.
- Public API client credentials remain a separate mechanism.
- Task 17 records the token format (Identity bearer tokens or MurimiOS-issued
  JWTs) in its pull request; it should then be added here as a note or a new
  ADR.

## Consequences

- No per-user fees, and user data stays in our database and region, which
  matters for [0015](0015-hosting-single-digitalocean-droplet.md) and
  [0016](0016-launch-markets.md).
- We own security-sensitive code paths: password storage, lockout, MFA,
  recovery and email delivery (task 14 provides delivery). They need careful
  review and testing.
- Enterprise single sign-on (SAML or OIDC federation with a customer's
  directory) is not part of this decision. Adding it later means external login
  providers in Identity or a federation server in front.
- The development header handler must stay Development-only.

## Evidence in code

What exists today, which task 17 builds on:

- `src/API/Program.cs` - JwtBearer against `Authentication:Authority` and the development-header switch.
- `src/API/Infrastructure/Access/DevelopmentHeaderAuthenticationHandler.cs`
- `src/API/Infrastructure/Tenancy/IdentitySecurityMiddleware.cs` - sessions, devices, security events and the `amr` check.
- `src/Domain/TenantMembership/TenantMembership.cs`, `src/Domain/IdentitySession/IdentitySession.cs`, `src/Domain/IdentityDevice/IdentityDevice.cs`, `src/Domain/SecurityEvent/SecurityEvent.cs`, `src/Domain/AccountRecoveryRequest/AccountRecoveryRequest.cs`
- `src/Application/IdentitySecurity/` - recovery cases.
- `src/Domain/PublicApiClient/PublicApiClient.cs` - the separate public API credential mechanism.
