# Subscription payments

Task 18 connects the provider-neutral SaaS billing model (plans, subscriptions, billing
accounts, invoices) to a payment processor. Stripe is the first provider. Everything outside
`src/Infrastructure/Payments/Stripe` talks to the processor through one port,
`IPaymentProvider` (`src/Application/Common/Payments`), and an architecture test fails if a
Stripe.net type is used anywhere else.

Card details never reach MurimiOS. Checkout, saving a payment method and self-service
(changing card, downloading invoices, cancelling) all happen on provider-hosted pages.
Tax is calculated by the provider; MurimiOS only records the tax amount it reports.

## How it fits together

```
PWA ──POST /api/v1/saas/billing/checkout──▶ API ──▶ provider hosted checkout ──▶ customer pays
PWA ──POST /api/v1/saas/billing/portal────▶ API ──▶ provider customer portal

provider ──POST /api/v1/payments/webhooks/{provider}──▶ API
    verify signature ─ reject: 400 + security event "PaymentWebhookRejected"
    known event id?  ─ yes: 200 {duplicate: true}
    store saas.payment_webhook_events row + outbox message (one transaction), 200
Worker outbox ──▶ ProcessWebhookEvent ──▶ TenantSubscription / BillingInvoice / DunningCase
Worker BillingWorker ──▶ RunDunning (every PollMinutes) and ReconcileBilling (daily)
```

### Endpoints

| Route | Auth | What it does |
|---|---|---|
| `POST /api/v1/saas/billing/checkout` `{planVersionId, billingEmail}` | `saas.billing.manage` | Creates the provider customer and the billing account on first use (`billingEmail` required then), returns `{provider, sessionReference, url, expiresAt}`. The PWA redirects to `url`. Refused with 409 while the tenant already has a paid subscription; use the portal instead. |
| `POST /api/v1/saas/billing/portal` | `saas.billing.manage` | Returns the hosted portal URL for the tenant's billing account. |
| `POST /api/v1/payments/webhooks/{provider}` | none (signature) | Provider deliveries, `application/json`, at most 512 KB. Unknown provider: 404. |

The existing platform-operator billing mutations (`/api/v1/saas/...`) are unchanged.
Return URLs are built from `Notifications:Links:BaseUrl` plus `Payments:CheckoutSuccessPath`
(`/billing/checkout/complete`), `CheckoutCancelPath`, `PortalReturnPath` and
`BillingPagePath` (all `/billing` by default). Checkout returns 409
`notification_links_not_configured` without a base URL.

### What each neutral event does

| Neutral event | Stripe events | Effect |
|---|---|---|
| SubscriptionUpdated | `customer.subscription.created`, `.updated`, `.paused`, `.resumed` | Creates the local subscription on first sight (plan version from the `murimios_plan_version_id` metadata set at checkout, which also cancels a replaced local subscription), else updates status and period. |
| SubscriptionCancelled | `customer.subscription.deleted` | Cancels the local subscription and closes its open dunning cases. |
| InvoiceFinalised | `invoice.finalized` | Records the local invoice (total, tax, amount due, due date) the first time it is seen. |
| PaymentFailed | `invoice.payment_failed` | Marks the subscription past due and opens a dunning case, or records a retry failure on the open one. |
| PaymentSucceeded | `invoice.paid` | Marks the invoice paid, resolves its dunning case and reactivates a past-due or suspended subscription. |
| DisputeOpened | `charge.dispute.created` | Stored with the dispute amount and reason in the event's outcome and logged as a warning for an operator. No automatic change. |

Every other Stripe event is acknowledged with 200 and not stored.

**Ordering.** Stripe does not guarantee delivery order. Each subscription stores the
provider time of the last state it accepted (`provider_state_at`); an older subscription
event is stored as `Ignored` with the reason in its outcome and changes nothing. A paid invoice is never
moved back by a later failed or finalised event.

**Idempotency.** `(provider, provider_event_id)` is unique across all tenants, checked by a
SECURITY DEFINER function before the insert and by the unique index when two deliveries
race. A redelivery after processing is a no-op.

**Tenant matching.** The webhook has no tenant header. `saas.resolve_payment_tenant` finds
the single billing account with that provider customer reference (or subscription
reference). A delivery that matches no tenant, or several, is stored with status
`Unmatched` under the reserved account tenant and not processed; reconciliation will flag
the subscription later.

## Dunning, grace period and suspension

On the first failed payment of an invoice a `saas.dunning_cases` row opens, the
subscription becomes **PastDue**, and the grace period starts. During the grace period the
tenant keeps full access (PastDue counts as a current subscription in the lifecycle
middleware, effective entitlements and usage recording).

`RunDunning` in the Worker, every `Payments:Dunning:PollMinutes` (15):

1. Sends the `billing-payment-reminder` email (task 14 delivery) to the billing email at each
   `ReminderDays` offset after the first failure (default 0, 3 and 7 days). Several overdue
   offsets after a Worker outage produce one email.
2. When `GraceDays` (default 14) have passed without payment, suspends the subscription
   through the existing `TenantSubscription.Suspend` lifecycle (API answers 402 from then on)
   and sends `billing-subscription-suspended`.

A later successful payment resolves the case and reactivates the subscription. Every step
(opened, retry failed, reminder sent, suspended, resolved, closed) is an append-only row in
`saas.dunning_steps`, with the email delivery id where one was sent. Database triggers
reject updates and deletes of those rows.

## Reconciliation

Once a day after `Payments:Reconciliation:HourUtc` (02:00 UTC), the Worker compares, per
billed tenant, the provider's subscriptions and invoices with the local ones and writes one
`saas.billing_reconciliation_runs` row and a `saas.billing_discrepancies` row per difference:
subscription missing locally or at the provider, status or period mismatch, invoice missing
at the provider, invoice status or total mismatch. It never changes local data. An operator
decides what to fix. Discrepancy rows are append-only. A failed run is stored with its
error and retried the next day.

## Configuration

```jsonc
"Payments": {
  "Provider": "stripe",              // "stripe", "fake" (Development only) or empty = off
  "Dunning": { "ReminderDays": [0, 3, 7], "GraceDays": 14, "PollMinutes": 15 },
  "Reconciliation": { "Enabled": true, "HourUtc": 2 },
  "Stripe": {
    "SecretKey": "rk_live_...",      // environment / secret store only
    "WebhookSigningSecret": "whsec_...",
    "WebhookToleranceSeconds": 300,
    "UseLookupKeys": true,
    "PriceMappings": [
      { "PlanCode": "producer", "PlanVersion": 1, "Currency": "USD", "Interval": 1, "PriceId": "price_..." }
    ]
  }
}
```

API and Worker both need the provider settings. In the DigitalOcean deployment they come
from `PAYMENTS_PROVIDER`, `STRIPE_SECRET_KEY` and `STRIPE_WEBHOOK_SIGNING_SECRET` in
`deploy/.env`. Startup fails on a malformed key. Keys are never logged; the options type
redacts itself.

### Stripe setup

1. Create a restricted key with write access to Customers, Checkout Sessions, Customer
   portal, Subscriptions and Refunds, and read access to Invoices, Prices, Charges and Disputes.
2. Configure the customer portal (payment methods, invoice history, cancellation).
3. Add a webhook endpoint `https://<api host>/api/v1/payments/webhooks/stripe` with the
   events `customer.subscription.created`, `customer.subscription.updated`,
   `customer.subscription.paused`, `customer.subscription.resumed`,
   `customer.subscription.deleted`, `invoice.finalized`, `invoice.paid`,
   `invoice.payment_failed` and `charge.dispute.created`. Copy its signing secret.
4. Create one recurring price per plan version, currency and interval. Either list them in
   `PriceMappings` (the entry with a plan version wins over one without), or give each price
   the lookup key `murimios:{plancode}:v{version}:{currency}:{month|year}` in lower case.
   Before checkout the adapter checks that the price's amount, currency and interval match the
   plan version, so a wrong mapping fails instead of charging a different amount. Zero-decimal
   (for example UGX, JPY) and three-decimal currencies are converted to minor units correctly.
5. Turn on Stripe Tax if tax is needed. MurimiOS records `total_taxes` from the invoice.

## Local development and tests

`Payments:Provider = fake` is set in both Development appsettings files. `FakePaymentProvider`
keeps state in memory, returns hosted URLs under `https://payments.fake.invalid/`, and signs
webhooks with HMAC-SHA256 in the `Fake-Signature` header (`Payments:Fake:WebhookSecret`). It
is refused outside Development.

No test calls Stripe. Stripe adapter tests use recorded event payloads
(`tests/Infrastructure.IntegrationTests/Contracts/stripe-*.json`) signed with Stripe.net's own
signature helper, and a stub `IHttpClient` for API calls. The opt-in PostgreSQL test
`PaymentIntegrationTests` walks checkout, webhooks, the whole dunning schedule with a
movable clock, suspension and reactivation through the API.

## Adding a provider

1. Create `src/Infrastructure/Payments/<Name>/` with an `IPaymentProvider` implementation
   and its options. Keep every SDK type in that folder, and copy the Stripe architecture
   rule in `tests/ArchitectureTests` for the new SDK.
2. Map the provider's webhook events to `PaymentEventType` in `ParseWebhookAsync`. Verify the
   signature with the provider's library and return `Rejected` when it fails, `Ignored` for
   events MurimiOS does not use. Fill `OccurredAt` from the provider's event time (used for
   out-of-order protection) and carry the tenant id and plan version id from the metadata
   you set at checkout.
3. Return amounts in major units and ISO 4217 currency codes.
4. Register it in `PaymentServiceCollectionExtensions` under a lower-case name. The name is
   stored on billing accounts and webhook events and forms the webhook route.
5. Subclass `PaymentProviderContractTests` in `tests/Infrastructure.IntegrationTests` for the
   new provider so it passes the same contract as the fake one, and add recorded payloads.
6. Per-country routing (task 28) will choose between registered providers; today exactly
   one provider is active.

## Known limits

- Dunning emails are queued in the control database. That is right while tenants live in
  the control database (the only placement in production today). A tenant placed in another
  database would not get its dunning emails delivered until the notification worker reads
  billing mail from the control database.
- The port's change-subscription, cancel and refund operations are implemented and tested
  but not yet called by an endpoint. Customers change and cancel through the hosted portal,
  which reaches MurimiOS through webhooks. Operator refunds are done in the Stripe dashboard.
- Disputes are stored and logged, not acted on.
- Price mapping is by configuration or Stripe lookup key. There is no stored mapping table.
