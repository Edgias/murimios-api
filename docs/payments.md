# Subscription payments

Task 18 connects the provider-neutral SaaS billing model (plans, subscriptions, billing
accounts, invoices) to a payment processor. Stripe is the first provider. Everything outside
`src/Infrastructure/Payments/Stripe` talks to the processor through one port,
`IPaymentProvider` (`src/Application/Common/Payments`), and an architecture test fails if a
Stripe.net type is used anywhere else.

Card details never reach MurimiOS. Checkout, saving a payment method and self-service
(changing card, downloading invoices, cancelling) all happen on provider-hosted pages.
Tax is calculated by the provider; MurimiOS only records the tax amount it reports.

Task 28 adds country routing. Several providers can be registered at once, a data-driven
routing table picks one per country and currency, and providers without automatic recurring
card billing (mobile money and similar) are supported through payment requests that
MurimiOS issues at each renewal. No real African provider is integrated yet: the owner adds
them per country by following [Adding a provider for a country](#adding-a-provider-for-a-country).

## How it fits together

```
PWA ──POST /api/v1/saas/billing/checkout──▶ API ──▶ provider hosted checkout ──▶ customer pays
PWA ──POST /api/v1/saas/billing/portal────▶ API ──▶ provider customer portal

provider ──POST /api/v1/payments/webhooks/{provider}──▶ API
    verify signature ─ reject: 400 + security event "PaymentWebhookRejected"
    known event id?  ─ yes: 200 {duplicate: true}
    store saas.payment_webhook_events row + outbox message (one transaction), 200
Worker outbox ──▶ ProcessWebhookEvent ──▶ TenantSubscription / BillingInvoice / DunningCase
Worker BillingWorker ──▶ RunManagedRenewals, PollPaymentRequests, RunDunning (every cycle)
                     └─▶ ReconcileBilling (daily, providers with automatic recurring only)
```

### Endpoints

| Route | Auth | What it does |
|---|---|---|
| `POST /api/v1/saas/billing/checkout` `{planVersionId, billingEmail}` | `saas.billing.manage` | Creates the provider customer and the billing account on first use (`billingEmail` required then), returns `{provider, sessionReference, url, expiresAt}`. The PWA redirects to `url`. Refused with 409 while the tenant already has a paid subscription; use the portal instead. |
| `POST /api/v1/saas/billing/portal` | `saas.billing.manage` | Returns the hosted portal URL for the tenant's billing account. 409 `billing_portal_not_supported` when its provider has no portal. |
| `POST /api/v1/payments/webhooks/{provider}` | none (signature) | Provider deliveries, `application/json`, at most 512 KB. Dispatched to the adapter registered under `{provider}`; an unknown key is 404 and nothing is stored. |
| `GET /api/v1/saas/payments/routes?includeRetired=` | `saas.read`, platform operator | Routing table, with the registered providers and their capabilities. |
| `PUT /api/v1/saas/payments/routes` `{countryCode, currency, provider, reason}` | `saas.manage`, platform operator | Adds a route, retiring the active one with the same key. `provider: null` means "no provider". |
| `POST /api/v1/saas/payments/routes/retire` `{countryCode, currency, reason}` | `saas.manage`, platform operator | Retires the active route with that key. |
| `GET /api/v1/saas/billing/provider` | `saas.read`, platform operator | The tenant's current provider assignment, its history and what routing would pick now. |
| `PUT /api/v1/saas/billing/provider` `{provider, reason}` | `saas.billing.manage`, platform operator | Changes the tenant's provider. Pending payment requests stay at the old provider (count returned). |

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

| PaymentRequestUpdated | (non-card providers) | Applies the provider's state to the local payment request; see below. |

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

## Routing, provider assignment and payment requests

**Registry.** Every adapter declares `PaymentProviderCapabilities`: countries and currencies
it serves, method kinds (card, mobile money), whether it charges automatically on a schedule,
hosted checkout, customer portal, refunds, payment requests, and a status poll interval.
`PaymentProviders` validates the declarations at startup and refuses duplicate keys.
`Payments:Provider` is the platform default; `Payments:Providers` lists additional keys.

**Routing table.** `saas.payment_routes` maps (country, currency) to a provider key. Either
part may be empty; the most specific active route wins (country and currency, then country,
then currency, then the empty "default" route), and without any route the configured platform
default is used. A route with no provider means "no payment provider for this country". The
table is global (not per tenant), append-only apart from retirement, and changed only through
the operator endpoints, each change recording who and why. The migrations seed no-provider
routes for ZW, BW, ZM, TZ, UG and KE, so those tenants are invoiced manually until a
provider is added. South Africa has no route and uses the platform default (Stripe in
production), by owner decision.

**Tenant assignment.** A tenant has one current provider in `saas.tenant_payment_providers`.
It is fixed from routing at the first checkout, or set by an operator. A change ends the old
row and adds a new one, so the history stays. A change never moves a payment that is already
in flight: pending payment requests finish at the provider that issued them. A routing change
does not move tenants that already have an assignment.

**Checkout.** When routing finds no provider, checkout returns 409
`no_payment_provider_for_country`; that is a normal state, not an error to alert on. For a
provider with automatic recurring and hosted checkout (Stripe), checkout is unchanged. For any
other provider, checkout creates a local invoice for the first period and a payment request,
and returns `{provider, sessionReference, url, expiresAt, paymentRequestId, invoiceId}`. The
`url` is the provider's approval page when it has one. Calling checkout again while a request is
pending returns the same request.

**Payment requests.** `saas.payment_requests` holds each request with its state (pending,
succeeded, failed, expired) and expiry. The first terminal state wins; a duplicate or late
callback changes nothing. Success pays the invoice, starts or renews the subscription and
resolves dunning; failure and expiry count as a failed payment attempt on the dunning case.
Providers that may never call back are polled by `PollPaymentRequests` no more often than the
adapter's `StatusPollInterval`, and a pending request past its expiry is marked expired.

**Managed renewal.** A subscription on a provider without automatic recurring is renewed by
MurimiOS (`managed_renewal_provider` is set). At period end `RunManagedRenewals` issues the
invoice and a payment request, moves the period forward and marks the subscription past due,
which opens the normal dunning case. Reminders, grace and suspension are unchanged; each
reminder also issues a fresh payment request when none is pending. A cancel-at-period-end
subscription is cancelled instead.

**Amounts.** Invoices keep the amount MurimiOS billed. The amount the provider charged and
the amount it settled (after its fees or currency conversion) are recorded separately on the
invoice and the payment request; a difference is logged, never written over the invoice.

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
  "Provider": "stripe",              // platform default: "stripe", "fake" (Development only) or empty
  "Providers": [ "fake-mobile-money" ], // additional registered providers, routed per country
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
is refused outside Development. `fake-mobile-money` (`FakeMobileMoneyProvider`) is a
non-card provider for the seven African markets: payment requests with an approval URL and
expiry (`Payments:FakeMobileMoney:RequestLifetimeMinutes`, default 15), a status poll interval
(`PollSeconds`, 120), a settlement fee (`SettlementFeePercent`, 1.5) so charged and settled
amounts differ, and callbacks signed in the `FakeMobileMoney-Signature` header. Set
`SendCallbacks: false` to exercise the polling path. It is also Development only. To try it
locally, add a route such as `{"countryCode": "ZW", "provider": "fake-mobile-money"}`.

No test calls Stripe. Stripe adapter tests use recorded event payloads
(`tests/Infrastructure.IntegrationTests/Contracts/stripe-*.json`) signed with Stripe.net's own
signature helper, and a stub `IHttpClient` for API calls. The opt-in PostgreSQL test
`PaymentIntegrationTests` walks checkout, webhooks, the whole dunning schedule with a
movable clock, suspension and reactivation through the API. `PaymentRoutingIntegrationTests`
covers the routing endpoints, a no-provider checkout and a full mobile money renewal cycle
against PostgreSQL. `ManagedPaymentTests` runs the same flows in memory with a fake clock,
including a missed callback recovered by polling and a duplicate callback.

## Adding a provider

1. Create `src/Infrastructure/Payments/<Name>/` with an `IPaymentProvider` implementation,
   its options and an `IPaymentProviderRegistration`. Keep every SDK type in that folder, and
   copy the Stripe architecture rule in `tests/ArchitectureTests` for the new SDK.
2. Map the provider's webhook events to `PaymentEventType` in `ParseWebhookAsync`. Verify the
   signature with the provider's library and return `Rejected` when it fails, `Ignored` for
   events MurimiOS does not use. Fill `OccurredAt` from the provider's event time (used for
   out-of-order protection) and carry the tenant id and plan version id from the metadata
   you set at checkout.
3. Return amounts in major units and ISO 4217 currency codes.
4. The registration's `Key` is a lower-case name. It is stored on billing accounts and
   webhook events and forms the webhook route. List it in `Payments:Provider` or
   `Payments:Providers`; registrations are found by reflection, so no existing file changes.
5. Subclass `PaymentProviderContractTests` (card providers: `CardPaymentProviderContractTests`)
   in `tests/Infrastructure.IntegrationTests` so the new provider passes the same contract as
   the fakes, and add recorded payloads.

## Adding a provider for a country

The reference is the fake mobile money provider: `src/Infrastructure/Payments/FakeMobileMoney/`
(provider, options, registration) and `FakeMobileMoneyProviderContractTests`. Nothing else in
the codebase knows about it. A real provider for, say, Zimbabwe is the same footprint plus a
routing row.

**Interface members to implement.**

| Member | Card provider with automatic billing | Payment-request provider (mobile money) |
|---|---|---|
| `Name`, `Capabilities` | required | required |
| `UpsertCustomerAsync` | create/update customer | return a stable reference (for example the tenant id) if the provider has no customers |
| `StartCheckoutAsync`, `StartSetupAsync`, `OpenCustomerPortalAsync` | required | throw `PaymentProviderException` (never called when the capabilities say no) |
| `Change/Cancel/Get/ListSubscriptions`, `GetInvoiceAsync` | required | throw or return null/empty (no provider-side subscriptions) |
| `RefundAsync` | if `Refunds` | if `Refunds` |
| `CreatePaymentRequestAsync` | throw | required: honour the idempotency key, amount, currency and `ExpiresAt` |
| `GetPaymentRequestAsync` | return null | required: current state, charged and settled amounts |
| `ParseWebhookAsync` | subscription/invoice events | `PaymentRequestUpdated` with a `PaymentRequestSnapshot` |

**Capability declaration.** Declare only what is true: the ISO 3166 country codes and ISO 4217
currencies the merchant account can collect, the method kinds, `AutomaticRecurring: false`
unless the provider itself charges on a schedule, `PaymentRequests: true`, and a
`StatusPollInterval` that respects the provider's rate limits (null if it has no status API).
Startup fails if the declaration is inconsistent. Routing refuses a route to a provider that
does not cover that country or currency.

**Configuration.** Bind options from `Payments:<Name>`; secrets come from environment variables
(add them to `deploy/.env.example` and `docs/deployment.md`). Validate in the registration and
throw on a missing or malformed key. Never log a key.

**Contract tests.** Subclass `PaymentProviderContractTests` with a stub HTTP handler and
recorded payloads from the provider's sandbox; implement `SignedDelivery()` and
`AdvanceClock`. Add tests for approval, decline, expiry and a callback the provider never
sends (polling).

**Owner checklist.**

1. Open a merchant account with the provider for the country, and confirm settlement currency,
   fees and payout account.
2. Create sandbox and live API keys; store live keys only in the server environment.
3. Register the callback URL `https://<api host>/api/v1/payments/webhooks/<key>` and copy its
   signing secret.
4. Add the key as `Payments__Providers__0: <key>` (next free index) and its secret variables to
   the API and Worker environment in `deploy/compose.prod.yaml` and `deploy/.env`, then deploy.
5. Run one sandbox payment end to end, then switch the route: `PUT /api/v1/saas/payments/routes`
   with the country, currency (optional) and the new key, giving a reason.
6. Existing tenants in that country keep "no provider" or their current assignment; move them
   with `PUT /api/v1/saas/billing/provider` when ready.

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
- Managed renewal invoices carry no tax (tax is 0) until a provider reports tax.
- A tenant changing from a managed provider to Stripe gets a new Stripe subscription at
  checkout; the managed one is cancelled when the Stripe subscription starts.
- Plans are priced in one currency. A route by currency only helps when plan versions exist
  in that currency.
