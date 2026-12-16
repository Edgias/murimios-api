# Connected-provider configuration

MurimiOS runs connected-agriculture ingestion in the worker process. Provider credentials are stored through the existing protected credential-reference service; do not put passwords, API keys, or bearer tokens in connection or feed configuration JSON.

## Generic MQTT sensors

Register an active `Sensor` connection with provider code `mqtt` and connection configuration such as:

```json
{
  "host": "mqtt.example.net",
  "port": 8883,
  "tls": true,
  "clientIdPrefix": "murimios",
  "keepAliveSeconds": 30,
  "sessionExpirySeconds": 86400
}
```

Store the protected credential payload as `{"username":"device-reader","password":"..."}`. Register an active `Sensor` feed for the target farm and device:

```json
{
  "topic": "farms/+/sensors/+",
  "qos": 1,
  "externalDeviceIdProperty": "deviceId",
  "observedAtProperty": "observedAt",
  "sequenceProperty": "sequence",
  "valuesProperty": "values",
  "units": {
    "soilMoisture": "%",
    "temperature": "C"
  }
}
```

Each message must be a JSON object. By default, `values` is an object whose numeric properties become sensor-channel readings. Property names can be changed in the feed configuration. The worker maintains a durable MQTT 5 session, reconnects with bounded backoff, and deduplicates messages before appending immutable readings.

## The Things Stack LoRaWAN

Register a `Sensor` connection with provider code `the-things-stack`. Use the cluster MQTT hostname, TLS port `8883`, and a protected credential containing the application username and API key:

```json
{
  "username": "my-application@my-tenant",
  "apiKey": "..."
}
```

Configure a feed topic such as `v3/my-application@my-tenant/devices/+/up`. The worker enforces MQTT 3.1.1, clean sessions, and QoS 0 for this provider. It reads device identity, frame counter, received time, decoded or normalized payload, firmware version, and gateway/location metadata from The Things Stack uplink envelope. Unit mappings use the same `units` object as generic sensor feeds.

## MQTT machinery telemetry

Register a `Machinery` connection with provider code `mqtt` and a `Machinery` feed. The feed uses the MQTT connection properties above and supports mappings for `externalEquipmentIdProperty`, `externalDeviceIdProperty`, `observedAtProperty`, `latitudeProperty`, `longitudeProperty`, `speedProperty`, `engineHoursProperty`, `fuelUsedProperty`, `workedAreaProperty`, `taskCodeProperty`, and `attributesProperty`. Normalized records are appended to the machinery telemetry store and linked to the farm's equipment and connected-device registries.

## Canonical machinery REST

Register a `Machinery` connection with provider code `canonical-rest`. Connection configuration supplies the HTTPS base URL and optional timeout; the feed supplies the relative endpoint:

```json
{
  "endpoint": "/v1/telemetry",
  "pageSize": 500
}
```

Credentials may use `{"scheme":"Bearer","token":"..."}` or `{"header":"X-Api-Key","value":"..."}`. The endpoint returns either a JSON array or an object with `records`, optional `nextCursor`, and optional `retryAfterSeconds`. Each record uses the canonical machinery telemetry property names described above. Cursor checkpoints, provider rate limits, raw-payload provenance, retries, deduplication, and dead lettering use the shared ingestion infrastructure.

## Canonical ERP documents

Register an `Erp` connection with provider code `canonical-rest`. A record contains `externalDocumentId`, `documentType`, `occurredAt`, optional `currency`, `totalAmount`, `counterparty`, `status`, and arbitrary `payload`. Documents are stored as inbound business-document exchanges with raw provenance and an idempotent external identifier.

## Canonical accounting statements

Register an `Accounting` connection with provider code `canonical-rest`. Each record contains `externalBatchId`, `periodStart`, `periodEnd`, `currency`, and `lines`. A line contains `externalLineId`, `occurredAt`, `accountCode`, `description`, `debit`, `credit`, and optional reconciliation dimensions such as farm, field, crop zone, livestock subject, and external document reference. The worker creates accounting import batches and immutable statement lines for the existing reconciliation workflow.

## QuickBooks Online accounting (task 19)

Provider code `quickbooks-online`, category `Accounting`. QuickBooks Desktop is not supported. Nothing in the automated tests calls Intuit; they run against recorded responses in `tests/Infrastructure.IntegrationTests/Fixtures/QuickBooks/`.

**App registration.** Create an app in the Intuit developer portal with the `com.intuit.quickbooks.accounting` scope and register the PWA page that receives the redirect. Configure the API and the Worker (they must share the Data Protection key ring) with:

| Setting | Meaning |
| --- | --- |
| `Integrations:QuickBooks:OAuth:ClientId`, `Integrations:QuickBooks:OAuth:ClientSecret` | Intuit app keys. Put them in secrets or environment variables, never in `appsettings.json`. |
| `Integrations:QuickBooks:OAuth:RedirectUri` | The registered redirect page in the PWA. |
| `Integrations:QuickBooks:Environment` | `production` (default) or `sandbox`; Intuit issues separate keys per environment, so this is app-wide. |
| `Integrations:QuickBooks:MinorVersion` | Defaults to 75 (Intuit retired 1 to 74 on 1 August 2025). |
| `Integrations:QuickBooks:MaximumRetries`, `RetryBaseDelay`, `MaximumRetryDelay` | Backoff for HTTP 429 and 5xx; defaults 4, 2 s, 60 s. `Retry-After` is honoured up to the maximum. |

Authorisation and token endpoints default to Intuit's (`https://appcenter.intuit.com/connect/oauth2`, `https://oauth.platform.intuit.com/oauth2/v1/tokens/bearer`).

**Connect.** Create an `Accounting` connection with provider code `quickbooks-online` (`POST /api/v1/integrations/connections`), then call the shared OAuth routes: `POST /api/v1/integrations/connections/{id}/oauth/authorize` returns the Intuit URL; after consent the PWA posts `{state, code, parameters: {realmId}}` to `.../oauth/callback`. The company id (`realmId`) and environment are written to the connection configuration; only the refresh token is stored, through the credential protector. Access tokens (one hour) live in memory. Intuit rotates the refresh token about every 24 hours and reusing a rotated one revokes the grant, so every refresh runs under a per-connection lock and the rotated token is saved immediately. If Intuit refuses the grant (`invalid_grant`), the connection moves to `NeedsReconnect`, polling stops, integration managers get a notification, and the user reconnects through the same two routes.

**Pull.** Add an `Accounting` feed on the connection for one farm. Optional feed configuration:

```json
{ "entities": ["JournalEntry", "Bill", "Purchase", "Invoice", "SalesReceipt"], "initialLookbackDays": 90, "includeMurimiJournals": false }
```

`entities` may also contain `Payment` and `BillPayment`; leave them out unless the books are kept on a cash basis, or the same cost appears twice for reconciliation. The first run queries transactions dated from the job window start (or the look-back); later runs use change data capture from the checkpoint, and fall back to `MetaData.LastUpdatedTime` queries when the checkpoint is older than 29 days or an entity reaches the 1,000-object capture cap. Each run produces one accounting import batch per currency (`qbo:{realmId}:{jobId}:{currency}`), one statement line per document, and one line per expense-debit or income-credit line of a journal entry. Line ids carry the QuickBooks `SyncToken`, so an edited document is imported again as a new version and an unchanged one is skipped. Journals created by MurimiOS (`MOS-` and `MOR-` document numbers) are never pulled back. Batches reconcile with the existing `POST /api/v1/finance/accounting-imports/{id}/reconcile`.

**Map.** `GET /api/v1/integrations/accounting/connections/{id}/accounts` lists the live chart of accounts. `PUT .../mappings` maps a cost centre (`kind` 2), a finance category (`kind` 1) or the balancing clearing account (`kind` 3, for example Accounts Payable) to an active account; `DELETE .../mappings/{mappingId}` removes one. `GET .../mappings?farmId=` returns the mappings and what is still unmapped: active cost centres, expense categories, whether the clearing account is set, and ledger accounts seen in pulled lines that no mapping uses.

**Push.** `POST .../journal-postings` with `{farmId, periodStart, periodEnd, currency}` prepares one balanced journal from that farm's expense transactions and reversals in the period and currency that no other live journal holds (transactions imported from accounting are excluded). Cost-centre allocations post to the cost centre's account; anything else posts to its category's account; the clearing account takes the other side. Unmapped items, inactive accounts, or a currency other than the company home currency when QuickBooks multi-currency is off block the journal with a `422` that lists them (recorded exchange rates are shown for information only, never used to convert). Then `POST .../journal-postings/{postingId}/approve` (permission `finance.reconcile`) and `POST .../push`. Nothing is pushed without that approval. The journal number (`MOS-` plus 16 hex characters) is looked up in QuickBooks before every create and the create carries a matching `requestid`, so repeating a push, or pushing after a crash, never creates a second entry. `POST .../reverse` with a reason posts a reversing journal (`MOR-...`) and releases the transactions; nothing is deleted in QuickBooks.

**Logging.** Every call logs the realm id, operation, status, attempt and Intuit's `intuit_tid`; tokens and response bodies are never logged.

## ISOXML task data (ISO 11783-10)

Task files are registered with `POST /api/v1/connected/farms/{farmId}/task-files`. Only `IsoXml` files are interpreted; `Adapt`, `Vendor`, `GeoJson` and `Csv` files keep the metadata-only lifecycle (received, validated, applied or delivered, rejected) and their preview reports `interpreted: false`. No vendor cloud API and no ADAPT framework is used.

### Import (machine to platform)

1. Store the archive in the tenant's media namespace (for example through an import or evidence upload) and register it as an `Import` `IsoXml` task file with its size and SHA-256.
2. `GET /api/v1/connected/task-files/{taskFileId}/isoxml-preview` reads the stored object, checks the size and SHA-256 against the registration, runs the malware scanner and parses `TASKDATA.XML`. Nothing is written.
3. `POST /api/v1/connected/task-files/{taskFileId}/isoxml-apply` records the ready tasks. The body may list `taskIds` (default: every ready task) and `overrides` per task (`fieldId`, `cropZoneId`, and per product `inputId` or `stockLotId`) to resolve what the preview could not match.

Supported subset, read from version 3 and version 4 files:

| Element | Use |
| --- | --- |
| `ISO11783_TaskData` | `VersionMajor` 3 or 4 is required; management software and task controller are reported. |
| `XFR` / `XFC` | External files (`PFD00001.XML` and similar) next to `TASKDATA.XML` are merged. |
| `LINKLIST.XML` | UUID link groups (type 1) map ISOXML ids to platform ids. Files exported by the platform carry the farm, field, input and work order UUIDs. |
| `PFD` / `PLN` type 1 / `LSG` / `PNT` | Partfield id, code, designator, area and boundary polygons (exterior and interior rings). |
| `PDT` | Product id and designator. |
| `TSK` | Task id, designator, status, partfield, default treatment zone. |
| `PAN` | Product allocations, with device element and quantity (`B`/`C`) when present. |
| `TZN` / `PDV` | Planned rates: DDI 0x0001 (volume per area), 0x0006 (mass per area), 0x000B (count per area). |
| `TIM` type 4 / `DLV` | Effective start and stop (or duration) and data log totals: DDI 0x0050 total volume (L), 0x0051 total mass (kg), 0x0052 total count, 0x0074 total area (m²). |

Binary time logs and grids (`TLG*.BIN`, `GRD*.BIN`) are listed as skipped and not read in this version, so totals come from the task's `TIM` records. Times without an offset are read in the farm's time zone, with a warning.

Matching per task, in order:

- Field: reviewer override, link-list UUID, field external reference equal to the partfield id, code or designator, then boundary overlap of at least 50% with a current field boundary, then the field the task file was registered against.
- Work order: link-list UUID for the task, else the task file's work order. The work order's work type becomes the operation type (otherwise `MachineryTask`).
- Crop zone: override, the work order's crop zone, or the single crop zone on the field whose season covers the task date.
- Product: override, link-list UUID, or a single farm input with the same name. Quantity comes from totals logged on the allocation's device element, the allocation's own quantity, or, for a single-product task, the largest logged total.
- Stock: when the linked work order already reserves the input, no stock moves (completing the work order consumes the reservation). Otherwise the quantity is issued from the single unexpired lot that holds enough stock, or from the lot chosen in an override.

Anything unmatched (field, boundary, product, unit dimension, stock lot, crop zone needed for an issue, or a missing effective time record) blocks that task only. Applying records each ready task through the same operation-recording path as offline sync commands (`RecordFieldOperation`, `RecordCropZoneOperation`, `ApplyInputToCropZone`), so sync changes, outbox events, inventory issues and auditing match manual entry. Each task is applied at most once per task file: an append-only `connected.machinery_task_applications` row (unique per task file and task id) holds the created operation and inventory movement ids, and later applies return `already_applied`. Operations are attached to the linked work order as results only while it is in progress or completed, because the database refuses results on other states. The task file moves to `Applied` once every task in it has been applied; until then it stays `Validated`.

XML parsing refuses DTDs and external entities and limits the archive to 50 MiB and 2,000 entries, each XML file to 20 MiB, nesting depth to 16, and a file to 250,000 elements, 200 external files and 1,000 tasks.

### Export (platform to machine)

`POST /api/v1/connected/work-orders/{workOrderId}/isoxml-export` with `{ "equipmentId": "..." }` generates a version 4 TASKDATA archive for a planned, assigned or in-progress work order. It contains the farm, the work order's crop zone boundary (or field boundary version) as a partfield, each reserved or consumed input resource as a product with its planned rate (resource quantity divided by area, as a volume, mass or count per area setpoint in the default treatment zone), one task linked to the work order, and `LINKLIST.XML` with the platform UUIDs. The archive is stored through media storage and tracked as a `Validated` `Export` task file. Download it with `GET /api/v1/connected/task-files/{taskFileId}/isoxml-export`. Marking it delivered stays a manual or adapter-driven `complete` transition.

## Operations and security

- The API runtime and worker use the least-privilege application database role. Cross-tenant MQTT discovery returns only opaque IDs and version stamps; each full configuration is subsequently loaded under that tenant's row-level-security context.
- Updating a connection, feed, or credential version restarts its subscription automatically. Disabling any of them removes the live subscription during discovery.
- TLS defaults to enabled. Plaintext MQTT must be explicitly configured and should be limited to isolated development networks.
- Health, ingestion jobs, attempts, feed freshness, raw records, outbox events, and dead letters provide the operational audit trail. Use replay only after correcting a permanent mapping or provider-data problem.
- Provider-specific production onboarding still requires endpoint contracts, credentials, data-processing terms, representative payload fixtures, and a live smoke test in the target provider account.
