# 28. Second payment adapter for African markets

Size: L. Migration: maybe. Depends on: 18.
**Blocked on an owner choice of provider** (see below).

## Goal

Customers in the seven African launch countries can pay their subscription
with locally used methods, mobile money above all, through a second adapter
behind the payment port from task 18.

## What the owner must settle first

1. Which legal entity will hold the merchant accounts, and in which country.
   Stripe only opens accounts for businesses registered in the countries it
   supports. On 14 December 2026 the planner found no evidence that Stripe
   offers direct accounts in any of the seven African countries; its
   subsidiary Paystack serves South Africa and Kenya. If the company is
   registered in Zimbabwe, task 18's Stripe adapter needs a US or EU entity to
   be usable at all. Customers anywhere can still pay such an account by
   international card.
2. Which regional provider to integrate. No single provider was confirmed for
   all seven countries. Candidates found, each to be checked on the provider's
   own coverage page before choosing: Paystack (South Africa, Kenya), Pesapal
   (reported for Kenya, Uganda, Tanzania, Zambia, Zimbabwe), DPO Pay (reported
   for Botswana, Zambia, Kenya, Tanzania), Flutterwave (coverage for these
   countries not confirmed), and Zimbabwean local options. The coverage notes
   come from secondary sources and may be out of date.

Until both are answered this brief cannot start.

## Requirements once unblocked

1. Implement `IPaymentProvider` for the chosen provider with no change to the
   port. If the port cannot express something the provider needs, change the
   port deliberately, update the Stripe and fake adapters, and explain why.
2. Mobile money is not a card: payments are customer-initiated or pushed for
   approval, often cannot be charged automatically each month, and confirm
   asynchronously. Model renewal for these methods as an invoice with a payment
   request and reminders (through task 14), with the existing grace period and
   suspension rules, instead of pretending they are stored cards.
3. Provider selection per tenant by country and currency (task 27), with a
   configuration table rather than code branches. A tenant has exactly one
   active provider at a time; switching is an explicit operation that keeps
   history.
4. Webhooks: verified, idempotent and persisted before processing, exactly as
   in task 18. Add a status poll for providers whose callbacks are unreliable.
5. Settlement currency and amounts are recorded as reported by the provider;
   differences from the invoice currency are recorded, not hidden.
6. The daily reconciliation job from task 18 covers this provider.

## Tests

- The port contract test suite from task 18 passes against the new adapter
  with recorded fixtures.
- Asynchronous confirmation, expired payment request, duplicate callback, and
  a renewal cycle for a non-card method with a fake clock.

## Scope limits

- No live or sandbox calls from automated tests.
- One provider in this task. A further provider repeats this brief.

## Acceptance criteria

- The architecture test from task 18 confines the provider's SDK or HTTP types
  to its adapter folder.
- `docs/payments.md` documents country routing and the non-card renewal model.
- Gap audit "SaaS/identity" row and `status.json` D024 updated.
