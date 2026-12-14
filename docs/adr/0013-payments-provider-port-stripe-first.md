# 0013. Payments: provider-neutral port, Stripe first, per-country providers for Africa

- Status: Accepted, implementation pending (owner decisions, 14 December 2026).
  Implementation is [task 18](../tasks/18-payments-stripe.md) for the port and
  Stripe, and [task 28](../tasks/28-country-payment-routing.md) for per-country
  routing.
- Date: 2026-12-14

## Context

The SaaS control plane already models plans, subscriptions, billing accounts,
invoices, entitlements and usage, but nothing talks to a payment processor:
invoices are changed by hand through the API. Launch markets are the USA, the
EU and seven African countries ([0016](0016-launch-markets.md)). Stripe does not
appear to open merchant accounts in any of the seven African countries, and
mobile money, not cards, is the common way to pay there.

## Decision

- **One port.** Billing logic talks to a provider-neutral payment interface,
  never to a provider SDK. Provider-specific code lives in adapters in
  Infrastructure.
- **Stripe is the first adapter**, for the USA and the EU, with a fake provider
  for tests. Task 18 adds the webhook pipeline, dunning and reconciliation.
- **Africa: the interface only, for now.** Task 28 extends the port so a
  tenant's provider is chosen by country, and so non-card methods can be
  represented: payer approval on a phone, asynchronous confirmation, expiry, no
  automatic recurring charge, unreliable callbacks. No African provider is
  integrated by this decision. The owner adds one provider adapter per country
  later; each is a new adapter class plus a configuration entry, with no change
  to billing logic.
- No live provider is called from tests or development; real charges need a
  separate authorisation (see `AGENTS.md`).

## Consequences

- Adding a processor is local work and cannot break the control plane.
- The port must be designed for the hardest case (mobile money) even though
  Stripe ships first, or task 28 will have to reshape it.
- Until a provider exists for a country, tenants there are invoiced manually,
  or through Stripe only if the business has an entity in a country Stripe
  supports.
- Each country adapter adds its own reconciliation, webhook and compliance work
  (for example, local tax invoices).

## Evidence in code

What exists today, which tasks 18 and 28 build on:

- `src/Application/SaasControlPlane/` - plans, subscriptions, billing accounts, invoices, usage.
- `src/Domain/BillingAccount/BillingAccount.cs`, `src/Domain/BillingInvoice/BillingInvoice.cs`, `src/Domain/TenantSubscription/TenantSubscription.cs`, `src/Domain/SaasPlanVersion/SaasPlanVersion.cs`, `src/Domain/UsageMeterPeriod/UsageMeterPeriod.cs`
- `src/API/Endpoints/SaasControlPlane/` - the manual invoice endpoints.
- `src/Domain/TenantRegionalSettings/TenantRegionalSettings.cs` - country and currency per tenant, the input to routing.
