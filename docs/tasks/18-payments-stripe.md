# 18. Payment provider port and Stripe adapter

Size: L. Migration: yes. Depends on: 01, 14 (dunning emails).

Owner decision, 14 December 2026: start with Stripe, and keep it replaceable.

## Goal

Subscriptions are charged, renewed and chased through a payment provider, with
Stripe as the first adapter behind a provider-neutral port so another processor
can be added without touching the SaaS control plane.

## Context

- `src/Application/SaasControlPlane` already has provider-neutral plans,
  subscriptions, billing accounts, invoices, entitlements and usage records
  (`BillingAccount`, `BillingInvoice`, `TenantSubscription`, `SaasPlanVersion`).
  Nothing talks to a processor; invoices are changed by hand through the API.
- African customers matter (launch markets are the USA, the EU and Africa) and
  Stripe does not operate in every African country. That is the practical
  reason the port must be clean: a second adapter is likely.

## Requirements

1. An Application port, `IPaymentProvider`, expressed in MurimiOS terms only:
   create or update customer, start a hosted checkout or setup session for a
   plan, change or cancel a subscription, fetch invoice status, issue a refund,
   and verify and parse a webhook into a small set of neutral events (payment
   succeeded, payment failed, subscription updated, subscription cancelled,
   invoice finalised, dispute opened). No Stripe types or identifiers with
   Stripe meaning cross the port; provider references are opaque strings stored
   with a provider name.
2. `StripePaymentProvider` in Infrastructure using the official `Stripe.net`
   package, and a `FakePaymentProvider` used by tests and Development. Selected
   by configuration; keys come from configuration or secret store and are never
   logged.
3. Card details never touch MurimiOS. Use Stripe-hosted Checkout and the
   customer portal.
4. A webhook endpoint per provider: signature verified, idempotent on the
   provider event id, persisted before processing, processed through the
   outbox so retries are safe. Unverified requests are rejected and logged as
   security events.
5. Neutral events drive the existing aggregates: invoice paid or failed,
   subscription renewed, past due, suspended or cancelled. Entitlement and
   suspension behaviour already implemented in the control plane must be reused,
   not duplicated.
6. Dunning: a configurable schedule of reminders after a failed payment
   (through task 14), a grace period, then suspension by the existing
   lifecycle. Each step is recorded.
7. A reconciliation job in the Worker compares provider state with local
   subscriptions and invoices daily and records discrepancies instead of
   silently fixing them.
8. Multi-currency: plan prices carry a currency; the adapter maps a plan
   version to a provider price by configuration or stored mapping.
9. Tax is out of scope except for passing through a provider-calculated tax
   amount onto the invoice record.

## Tests

- Port contract tests run against the fake provider.
- Stripe adapter tests use recorded webhook payloads and the library's
  signature utilities; no network calls and no real keys.
- Webhook idempotency, out-of-order events, and a failed payment walking the
  whole dunning schedule with a fake clock.
- Database cases for new tables.

## Scope limits

- No live or test-mode calls to Stripe from automated tests.
- No second provider yet. Write `docs/payments.md` describing how to add one.
- Platform-operator authorisation on billing mutations stays as it is.

## Acceptance criteria

- No type from `Stripe.net` is referenced outside the adapter's folder; add an
  architecture test for this.
- OpenAPI baseline diff contains only checkout, portal and webhook routes.
- Gap audit "SaaS/identity" row and `status.json` D024 updated.
