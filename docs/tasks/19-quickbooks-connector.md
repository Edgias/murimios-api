# 19. QuickBooks Online accounting connector

Size: L. Migration: maybe. Depends on: 07, 09.

Owner decision, 14 December 2026: the first accounting integration is
QuickBooks.

## Goal

A tenant can connect a QuickBooks Online company, pull its chart of accounts
and posted transactions into MurimiOS for reconciliation, and push approved
production cost journals back, through the existing provider-integration
framework.

## Context

- Provider framework: `src/Application/ProviderIntegration` (connections,
  feeds, credentials, rotation), `IProviderAdapter`, the scheduled ingestion
  store and `ProviderIngestionWorker`.
- `CanonicalAccountingRestAdapter` in
  `src/Infrastructure/Integrations/CanonicalRestAdapters.cs` is a generic
  inbound-only adapter. Use it as the shape to follow, not as a base to bend.
- Finance side: `src/Application/Finance/ImportAccounting`,
  `GetAccountingImport`, `ReconcileAccounting`; domain `AccountingImportBatch`,
  `AccountingReconciliation`.
- Credentials are protected through `IIntegrationCredentialProtector`.
- "QuickBooks" here means QuickBooks Online and its REST API with OAuth 2.0.
  QuickBooks Desktop is out of scope. Check Intuit's current developer
  documentation for endpoints, scopes, rate limits and token lifetimes.

## Requirements

1. OAuth 2.0 authorisation-code connection flow: start, callback with state
   validation, token storage through the credential protector, automatic
   refresh, and clean handling of a revoked or expired refresh token (the
   connection moves to a "needs reconnect" state and raises a notification).
2. Pull: chart of accounts, and posted transactions for a date window
   (journal entries, bills, invoices, payments, at minimum what reconciliation
   needs), incrementally using the provider's change tracking. Results land in
   the existing accounting import batch so the existing reconciliation use
   case works unchanged.
3. Account mapping: a tenant maps MurimiOS cost centres and categories to
   QuickBooks accounts. Unmapped items block push and are reported in pull.
4. Push: an approved set of MurimiOS finance transactions for a period is
   posted as a journal entry. Idempotent (a stored external id per posting, and
   a check before create), never automatic without an explicit approval call,
   and reversible by posting a reversing entry rather than deleting.
5. Currency: postings carry their currency. If the QuickBooks company is not
   multi-currency and the amounts differ from its home currency, refuse and
   explain; use the exchange rates from task 09 only for display.
6. Respect rate limits with backoff. Every call is logged with the realm and
   operation, never with tokens.
7. Provider code is registered like the other adapters and documented in
   `docs/connected-provider-configuration.md`.

## Tests

- Adapter tests against recorded JSON fixtures with a fake HTTP handler, as in
  `tests/Infrastructure.IntegrationTests/ConnectedProviderAdapterTests.cs`.
- Token refresh, revoked token, pagination, rate-limit backoff, duplicate push.
- End-to-end with fakes: pull, reconcile, map, approve, push.

## Scope limits

- No calls to Intuit from automated tests, sandbox or otherwise.
- No payroll, inventory or tax objects.
- No second accounting product. Keep QuickBooks specifics inside the adapter so
  Xero or Sage can follow the same ports.

## Acceptance criteria

- Reconciliation works on a QuickBooks-sourced batch with no change to
  `ReconcileAccounting`.
- OpenAPI baseline diff contains only connect, mapping and push routes.
- Gap audit "Finance" and "Machinery, sensors and ERP" rows and `status.json`
  D009 and D014 updated.
