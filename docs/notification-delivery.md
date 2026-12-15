# Notification and email delivery

Added by task 14 (December 2026). Email is the only channel; SMS, push and
WhatsApp would be further `INotificationChannel` adapters behind the same port.

## How a message travels

1. A use case asks for delivery. Delivery is opt-in per request through
   `sendEmail: true` on:
   - `POST /api/v1/notifications` (email to the recipient membership, unless they
     turned email off for that category in `notification-preferences`; no stored
     preference means email is allowed),
   - `POST /api/v1/supplier-portal/invitations` (invitation link to the invited
     address),
   - `POST /api/v1/supplier-portal/suppliers/{id}/self-service-actions` (claim or
     detach link to the hosted supplier's address).
   Responses keep their existing shape.
2. In the same transaction the use case writes a `notifications.notification_deliveries`
   row (template key, category, SHA-256 hash of the address, no address and no
   values), a first `notification_delivery_events` row, and a
   `Notification.DeliveryRequested` outbox message. The address and the message
   values, including any action link, are encrypted with ASP.NET Core Data
   Protection (purpose `MurimiOS.NotificationDeliveryPayload.v1`) inside the outbox
   payload. Raw tokens are never written to the delivery log, the audit trail or logs.
3. The Worker's outbox dispatcher hands these messages to
   `NotificationDeliveryOutboxHandler` instead of the broker. It sets the tenant for
   row-level security, decrypts the payload, renders the template and sends it.
4. A failure is recorded on the delivery (redacted error, next attempt time) and
   then goes through the normal outbox retry with exponential backoff
   (`Outbox:InitialRetrySeconds`, `Outbox:MaximumRetrySeconds`). After
   `Outbox:MaximumAttempts` the delivery and the outbox message are dead-lettered.
   A delivery already recorded as sent is never sent again on redelivery.
5. `GET /api/v1/notification-deliveries?status=4` (permission
   `notifications.manage`) lists dead-lettered deliveries; status 1 pending,
   2 sent, 3 retry scheduled, 4 dead-lettered.

## Configuration

API and Worker must share the Data Protection key ring
(`Storage:DataProtectionKeyRoot`, application name `MurimiOS`), or the Worker
cannot decrypt queued payloads.

| Setting | Where | Notes |
| --- | --- | --- |
| `Notifications:Links:BaseUrl` | API | Absolute URL of the app that serves the link pages. Required before `sendEmail` works on supplier links; requests answer 409 `notification_links_not_configured` otherwise. |
| `Notifications:Links:SupplierInvitationPath` | API | Default `/supplier-portal/invitations/accept#token={token}`. |
| `Notifications:Links:SupplierSelfServicePath` | API | Default `/supplier-portal/actions#token={token}`. The token sits in the fragment so it never reaches server access logs. |
| `Notifications:Email:Provider` | Worker | `Logging` (Development default: writes the rendered message to the log with links and the address redacted, sends nothing) or `Smtp` (production default). |
| `Notifications:Email:Smtp:*` | Worker | `Host`, `Port` (587), `Security` (`StartTls`, `SslOnConnect`, or `None` in Development only), `UserName`, `Password`, `FromAddress`, `FromName`, `TimeoutSeconds`. Supply the password from the environment or a secret store, for example `Notifications__Email__Smtp__Password`. The Worker refuses to start with `Smtp` selected and no host or from address. |

In production these come from `deploy/.env` (`APP_BASE_URL`, `SMTP_*`); see
[deployment](deployment.md). Both containers mount the same `keys` volume.

The PWA pages behind the two link paths do not exist yet; the paths are
configuration so they can follow the app's routes.

## Templates

Embedded resources under `src/Infrastructure/Notifications/Templates/{culture}/`:
`{key}.subject.txt`, `{key}.txt` and `{key}.html`. `{{name}}` inserts a value
(HTML-encoded in the HTML body) and `{{#name}}...{{/name}}` keeps a block only when
the value is not empty. Lookup tries the requested culture, its parents, then `en`,
so adding a language means adding a folder.
