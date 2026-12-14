# 28. Per-country payment provider interface

Size: M. Migration: yes. Depends on: 18, 27.

Owner decision, 15 December 2026: for Africa, build the interface only. The
owner will add a provider integration for each supported country later.

## Goal

The payment layer can route each tenant to a provider chosen by country and
can represent payment methods that are not cards, mobile money above all, so
that adding a provider for a country later means writing one adapter class and
one configuration entry, with no change to billing logic.

No real provider is integrated in this task.

## Context

- Task 18 creates `IPaymentProvider`, a Stripe adapter, a fake provider, the
  webhook pipeline, dunning and reconciliation. It assumes one configured
  provider and card-style automatic renewal.
- Task 27 gives each tenant a country and currency through market profiles.
- First African markets: Zimbabwe, South Africa, Botswana, Zambia, Tanzania,
  Uganda and Kenya. Stripe does not appear to open merchant accounts in any of
  them, so these tenants will not be routed to Stripe by default.
- Mobile money differs from cards in ways the interface must carry: the payer
  approves each payment on their phone, payments confirm asynchronously and
  can expire, automatic monthly charging is often unavailable, and some
  providers deliver callbacks unreliably.

## Requirements

1. Provider registry: adapters register under a stable provider key and declare
   their capabilities (countries, currencies, payment method kinds, whether
   they support automatic recurring charges, hosted checkout, refunds, status
   polling). Registration is by dependency injection so a new adapter needs no
   edits to existing code.
2. Routing: a data-driven table maps country and currency to a provider key,
   with a platform default. Platform operators manage it through use cases
   under the SaaS control plane. A tenant has exactly one active provider at a
   time; changing it is an explicit, audited operation that keeps history and
   never moves an in-flight payment.
3. A country with no provider configured is a normal state, not an error:
   subscriptions for such tenants are invoiced and can be marked paid manually
   by a platform operator, as the control plane allows today. Checkout returns
   a clear "no payment provider for this country" result.
4. Extend the port from task 18, deliberately and with the Stripe and fake
   adapters updated, to cover non-card flows:
   - a payment request that the payer completes out of band, with states
     pending, succeeded, failed and expired, and an expiry time;
   - a status query for providers without dependable callbacks, and a Worker
     poll for pending requests that respects each adapter's declared interval;
   - a capability check so billing asks "can this provider charge
     automatically?" instead of assuming it.
5. Renewal for providers without automatic charging: at period end the system
   issues an invoice and a payment request, reminds the customer through task
   14, and applies the existing grace period and suspension rules. Card
   providers keep the behaviour from task 18.
6. Webhook endpoints are addressed per provider key and dispatched to the
   matching adapter for verification and parsing; an unknown key is rejected.
   Persistence, idempotency and outbox processing are unchanged from task 18.
7. Amounts: record the invoice currency and amount, and separately whatever the
   provider reports as charged and settled. Differences are recorded, not
   hidden.
8. A second fake adapter, `FakeMobileMoneyProvider`, used only in tests and
   Development, that behaves like a pay-by-approval provider (asynchronous
   confirmation, expiry, optional missing callback). It is the proof that the
   interface works for a non-card provider and the template for real ones.
9. `docs/payments.md` gains "Adding a provider for a country": the interface
   members to implement, the capability declaration, configuration, the
   contract test suite to pass, and a checklist of what the owner must obtain
   from the provider (merchant account, keys, callback registration).

## Tests

- The port contract suite from task 18 is extended for the new members and
  runs against Stripe (fixtures), the fake card provider and the fake mobile
  money provider.
- Routing: by country, by currency, default, no provider, provider change with
  history.
- A full renewal cycle on the fake mobile money provider with a fake clock:
  request, reminder, expiry, new request, payment, and separately the path to
  suspension.
- Missing callback recovered by polling; duplicate callback ignored.
- Database cases for the new tables.

## Scope limits

- No real African provider, no SDKs, no network calls.
- No change to plan, entitlement or suspension rules.
- Do not generalise beyond what the two fakes and Stripe need. Real providers
  will show what else the port requires.

## Acceptance criteria

- Adding a provider requires only a new adapter class, its registration and a
  routing row; show this in the PR by pointing at the fake mobile money
  provider's footprint.
- The architecture test from task 18 still confines provider-specific types to
  adapter folders.
- OpenAPI baseline diff contains only routing management routes and the
  per-provider webhook route.
- Gap audit "SaaS/identity" row and `status.json` D024 updated.
