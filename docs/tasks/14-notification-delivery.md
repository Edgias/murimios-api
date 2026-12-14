# 14. Notification delivery channel

Size: M. Migration: yes. Depends on: 01.

## Goal

Notifications and supplier action links can leave the system through a
pluggable delivery channel, starting with email over SMTP, with a delivery log.
Today notifications are in-app rows only, and a supplier invitation's token is
returned in the API response for someone to pass on by hand.

## Context

- `src/Application/Notification` and `src/Domain/NotificationRecord`,
  `NotificationPreference`.
- `src/Application/SupplierWorkflow/CreateInvitation` returns
  `{ invitation, token }`; `src/Application/SupplierCompletion/IssueSelfService`
  does similar for claim and detach links. Only token hashes are stored.
- The outbox and worker already give at-least-once background processing with
  leases and retries; build on them.
- `AGENTS.md`: never send real messages in tests or development.

## Requirements

1. An Application port, for example `INotificationChannel`, with a channel name
   and a send method taking recipient, template key, culture and a small
   dictionary of values. No HTML or SMTP types in Application.
2. Infrastructure adapters: `Logging` (default in Development; writes the
   message to the log with tokens redacted) and `Smtp` (configured host, port,
   credentials from configuration or secret store, TLS required outside
   Development). Selected by configuration like `Messaging:Publisher` is.
3. A delivery record per attempt: notification id, channel, recipient hash,
   status, attempt count, last error, timestamps. Append-only status history;
   tenant-owned with row-level security.
4. Delivery happens in the Worker, triggered through the outbox, with bounded
   retries and backoff matching outbox conventions. A permanently failing
   delivery is dead-lettered and visible through a list endpoint.
5. Supplier invitation and self-service issue use cases enqueue delivery of the
   action link when the caller asks for it. The base URL for links comes from
   configuration. The raw token must not be written to the delivery record, the
   audit trail or logs.
6. User notification preferences are honoured: a user who opted out of a
   category on a channel is not sent it.
7. Templates are plain text plus simple HTML, stored as embedded resources,
   with English as the only language for now and the lookup shaped so more can
   be added.

## Tests

- Unit tests with a fake channel: preference filtering, retry then success,
  dead-letter after the maximum attempts, token redaction.
- SMTP adapter test against an in-process fake listener or by asserting the
  built message; no network calls.
- One database case for row-level security on the delivery table.

## Scope limits

- Email only. SMS, push and WhatsApp are future channels behind the same port.
- No marketing or bulk sending features.
- This task must work once task 07 lands (deliveries enqueued in a dedicated
  database). Use the outbox so it inherits that routing.

## Acceptance criteria

- With the Logging channel, creating an invitation with delivery requested
  results in a delivery record reaching a sent state.
- Existing invitation responses keep their current shape; delivery is opt-in.
- Gap audit "Supply network" row and `status.json` D017 updated.
