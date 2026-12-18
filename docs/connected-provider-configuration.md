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

Task files are registered with `POST /api/v1/connected/farms/{farmId}/task-files`. Only `IsoXml` files are interpreted; `Adapt`, `Vendor`, `GeoJson` and `Csv` files keep the metadata-only lifecycle (received, validated, applied or delivered, rejected) and their preview reports `interpreted: false`. The ISOXML reader and writer use no vendor cloud API and no ADAPT framework; the John Deere connector below stages its completed operations as ISOXML so they go through the same preview and apply.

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

`POST /api/v1/connected/work-orders/{workOrderId}/isoxml-export` with `{ "equipmentId": "..." }` generates a version 4 TASKDATA archive for a planned, assigned or in-progress work order. It contains the farm, the work order's crop zone boundary (or field boundary version) as a partfield, each reserved or consumed input resource as a product with its planned rate (resource quantity divided by area, as a volume, mass or count per area setpoint in the default treatment zone), one task linked to the work order, and `LINKLIST.XML` with the platform UUIDs. The archive is stored through media storage and tracked as a `Validated` `Export` task file. Download it with `GET /api/v1/connected/task-files/{taskFileId}/isoxml-export`. Marking it delivered stays a manual `complete` transition, or the John Deere delivery route below sends it and marks it delivered.

## John Deere Operations Center (task 20)

Provider code `john-deere`, connection category `Machinery`. One connection is one Deere user grant plus one selected Deere organisation. The connector reads machines, field boundaries, completed field operations and fleet telemetry, and pushes approved work orders to the organisation's Files as ISOXML. It never calls Deere from tests; everything below was built from Deere's published API documents and has to be checked in the sandbox before production (see "Before production" below).

### Server configuration

Settings live under `Integrations:JohnDeere` in the API and the Worker (both need the same values and the same Data Protection key directory, because the OAuth state and the stored refresh token are protected with it). Secrets come from environment variables or a secret store, never from committed files:

| Key | Default | Notes |
| --- | --- | --- |
| `OAuth:ClientId`, `OAuth:ClientSecret` | none | From the application on developer.deere.com. Until they and the redirect URI are set, authorise returns 409 `oauth_provider_not_configured`. |
| `OAuth:RedirectUri` | none | The PWA page that receives Deere's redirect and posts `code` and `state` to the callback route. Register the same URI on the Deere application. |
| `OAuth:AuthorizationEndpoint`, `OAuth:TokenEndpoint` | `https://signin.johndeere.com/oauth2/aus78tnlaysMraFhC1t7/v1/authorize` and `/v1/token` | Deere's Okta authorisation server. |
| `OAuth:Scopes` | `ag1 eq1 files offline_access` | `ag1` fields, boundaries and field operations; `eq1` equipment; `files` work order push; `offline_access` is required for refresh tokens. Add `ag2`/`eq2` only if a later feature writes those resources. |
| `ApiBaseUrl` | `https://sandboxapi.deere.com/platform` | Production: `https://api.deere.com/platform`. |
| `EquipmentApiBaseUrl` | `https://equipmentapi.deere.com/isg` | Equipment API (machines and implements). |
| `AempBaseUrl` | `https://sandboxaemp.deere.com` | ISO 15143-3 fleet telemetry. Production: `https://partneraemp.deere.com`. |
| `MaxRequestsPerRun` | `40` | Default request budget for one sync job. A feed can override it with `maxRequests` (1 to 500). |
| `MaxInlineRetryAfterSeconds` | `5` | A 429 with a `Retry-After` up to this many seconds is waited out once inside the job; longer waits fail the job as retriable so the scheduler's backoff takes over. |

### Connecting an organisation

1. `POST /api/v1/integrations/connections` with `providerCode: "john-deere"`, `category: "Machinery"` and `configurationJson: "{}"`.
2. `POST .../connections/{id}/oauth/authorize` returns Deere's sign-in URL (PKCE S256, a signed state that expires after 15 minutes). The user signs in at Deere.
3. The PWA's redirect page posts `{ "state", "code" }` to `.../connections/{id}/oauth/callback`. The refresh token is stored encrypted as a new credential version; the access token is only cached in memory.
4. `GET .../connections/{id}/accounts` lists the user's Deere organisations with `isConnected`. An organisation that has not yet shared its data with this application returns a `connectUrl`: open it so an organisation administrator can approve the application on Deere's Connections page, then list again.
5. `PUT .../connections/{id}/account` with `{ "accountId": "<organisation id>" }` stores the organisation on the connection. Then activate the connection and add feeds.

If Deere refuses the refresh token (`invalid_grant`: the user revoked access, the token expired, or the password changed), the connection moves to `NeedsReconnect` (status 5), its credential is revoked, every member who can manage integrations gets a notification, and sync jobs stop with `oauth_reconnect_required`. Running steps 2 and 3 again reactivates it. The same OAuth pieces serve the QuickBooks connector (task 19).

### Feeds

Add `Machinery` feeds to the connection, one per resource, with feed configuration:

| `resource` | Reads | Writes | Checkpoint |
| --- | --- | --- | --- |
| `equipment` | Equipment API, 100 per page | Equipment on the feed's farm. Matched first by provider link, then by serial number (or engine serial), so existing equipment is linked, never duplicated. Archived machines are skipped. | Page offset |
| `boundaries` | `organizations/{org}/fields?embed=activeBoundary` | One GeoJSON geospatial import job (preview) per page of changed boundaries. Never applied: a reviewer applies it through the geospatial import flow. Each feature carries the Deere field id as `externalReference`. | Next-page link |
| `fieldOperations` | For each field, `fieldOperations` with `embed=measurementTypes` in a date window | An `Import` `IsoXml` task file per completed seeding, application, harvest or tillage operation, in `Received`, for the task 13 preview and apply. Machines on the operation are matched or created as equipment. Carting and other types are skipped. | Window (`since`, window start and end) and the position in the field list |
| `telemetry` | ISO 15143-3 fleet snapshot (`/Fleet/{page}`) | Machinery telemetry: location, cumulative engine hours, fuel remaining (%). A machine not yet on the farm is rejected (`equipment_missing`); sync equipment first. | Next link |

Optional feed keys: `maxRequests`; for `fieldOperations` also `initialDays` (first sync looks back this far, default 30), `windowDays` (default 7) and `lookbackDays` (each window re-reads this many earlier days to catch late uploads and corrections, default 3). Polling intervals are the feed's normal schedule settings; suggested starting points are equipment daily, boundaries daily, field operations hourly in season and telemetry every 15 minutes. When a job uses its request budget it saves the checkpoint and the next poll continues from there.

Deere offers event subscriptions (webhooks) for some resources. They are not used yet: the connector polls, and the checkpoints are built so a webhook can later just trigger an early poll.

### Idempotency and corrections

Every Deere object is kept in `integrations.provider_entity_links` with the connection, resource type, Deere id, the local entity and a hash of the mapped content. Raw records are also de-duplicated by the ingestion pipeline. A re-sync of unchanged data creates nothing. When Deere corrects an operation that is still waiting for review, the waiting task file is rejected as superseded and a new one is staged. When the earlier file was already applied, the corrected record is rejected with `operation_corrected_after_apply`, so the recorded operation is corrected by hand instead of being counted twice.

### Units and coordinates

Conversion happens in the adapter: areas to hectares (`ha`, `ac`, `m2`, `ft2`), quantities to L, kg or each (gallons, quarts, pints, fluid ounces, pounds, ounces, tons, tonnes, seeds, thousands of seeds), rates to the same per hectare (ids like `gal1ac-1`). Bushels and percentages have no safe conversion: the value is left out and the staged file carries a warning. Boundaries are WGS 84 latitude and longitude from Deere and are written as GeoJSON (longitude, latitude). The staged ISOXML stores area in m² and totals in whole L, kg or seeds (ISOXML integer data log values), so very small totals round. Harvest yield is kept in the provider record but is not written into the task file, because the task 13 apply flow records inputs, not outputs.

### Pushing a work order

Export the work order with the ISOXML export route above, then `POST .../connections/{id}/task-files/{taskFileId}/deliveries`. The file must be a `Validated` `Export` `IsoXml` file; its stored bytes are checked against the registered SHA-256, uploaded to the organisation's Files (`POST organizations/{org}/files`, then `PUT files/{id}`), and the task file moves to `Delivered` with the Deere file id. Repeating the call returns the first delivery. From Files, the operator sends the plan to a display with Deere's wireless data transfer.

### Rate limits and errors

Each job has a request budget. A 401 refreshes the access token once and retries. A 429 waits once if `Retry-After` is short, otherwise the job fails as retriable (`john_deere_rate_limited`) and the scheduler backs off. 403 (`john_deere_access_denied`) usually means the organisation has not approved the application or a scope is missing, and is not retried. 5xx, 408 and 425 are retried. The client only follows links on `deere.com` hosts so the bearer token never leaves Deere. Fleet telemetry goes through the ISO 15143-3 mapper shared with CNH (see the CNH section). Logs name the connection, operation and status, never tokens or payloads.

### Before production (owner actions)

Deere grants production API access per application after review. The owner needs to:

1. Create an organisation and application on developer.deere.com, accept the API terms, and register the redirect URI.
2. Build and test against the sandbox with a Deere sandbox organisation that has fields, machines and field operations, and confirm the field names this connector reads (especially measurement names, `applicationProductTotals`, `fieldOperationMachines` and the AEMP fleet layout) against real responses.
3. Request production access for the APIs used (Operations Center field and field-operation APIs, Equipment API, Files API, and ISO 15143-3 fleet telemetry, which Deere approves separately). Deere asks for a description of the product and the data it uses, the requested scopes, a privacy policy and terms of use, screenshots or a demo of the connection flow, and the support contact.
4. After approval, switch `ApiBaseUrl` and `AempBaseUrl` to the production hosts and set the production client id and secret.

## CNH FieldOps (task 21)

Provider code `cnh-fieldops`, connection category `Machinery`. Covers Case IH, New Holland and STEYR machines connected to a FieldOps account. One connection is one CNH user grant plus one selected FieldOps company. The connector reads vehicles, field boundaries, completed operations and fleet telemetry, and uploads approved work orders to the company's files as ISOXML. It is built on the task 20 pieces: the shared OAuth helper (`OAuthAccessTokenService`, reconnect state), the provider-neutral `ProviderMachineryRecorder` (review-before-apply staging) and `integrations.provider_entity_links` (idempotency). It never calls CNH from tests. Endpoints and field names come from CNH's FieldOps OpenAPI document (version 1.0.0, the export behind develop.cnh.com's Swagger pages) and the public guides on develop.cnh.com; they have to be checked in CNH's staging environment before production (see "Before production" below).

### Server configuration

Settings live under `Integrations:Cnh` in the API and the Worker (same values and the same Data Protection key directory in both). Secrets come from environment variables or a secret store:

| Key | Default | Notes |
| --- | --- | --- |
| `OAuth:ClientId`, `OAuth:ClientSecret` | none | From the application on the CNH Developer Portal. Staging and production have different credentials. |
| `OAuth:RedirectUri` | none | The PWA page that receives CNH's redirect (the application's CallbackUrl on the portal). |
| `OAuth:AuthorizationEndpoint`, `OAuth:TokenEndpoint` | `https://stg.identity.cnhind.com/authorize` and `/oauth/token` | CNH identity (Auth0). Production: `https://identity.cnhind.com/...`. |
| `OAuth:Scopes` | `offline_access` | Required for refresh tokens. |
| `OAuth:ClientAuthentication` | `RequestBody` | CNH's token endpoint takes `client_id` and `client_secret` as form fields (the shared token client also sends `redirect_uri` on refresh in this mode). Other providers keep the default `Basic`. |
| `Audience` | `https://sandbox.api-data.cnh.com/` | The `audience` authorisation parameter. Production: `https://api-data.cnh.com/`. |
| `Connection` | `STG-ADFS-CONN` | The `connection` authorisation parameter. Production agriculture: `PROD-ADFS-CONN`. |
| `ApiBaseUrl` | `https://stg.api-data.cnh.com/v1` | Production: `https://api-data.cnh.com/v1`. |
| `SubscriptionKey` | none | The environment-specific API subscription key from the portal, sent as `Ocp-Apim-Subscription-Key`. A secret. Sync jobs fail with `cnh_subscription_key_missing` until it is set. |
| `MaxRequestsPerRun` | `200` | Default request budget for one sync job; a feed can override it with `maxRequests` (1 to 1000). |
| `MaxInlineRetryAfterSeconds` | `5` | A 429 with a short `Retry-After` is waited out once inside the job; longer waits fail the job as retriable. |
| `MaxOperationFileBytes` | `52428800` | Largest operation file downloaded to read ISOXML totals (1 to 50 MiB). |

### Connecting a company

Same steps as Deere: create the connection with `providerCode: "cnh-fieldops"`, `category: "Machinery"`, authorise (the sign-in URL carries `audience` and `connection`), post the callback, list accounts, then `PUT .../account` with the FieldOps company id (for example `ACC000001111`). Accounts are the companies from `GET /companies`; all are listed as connected, because CNH grants access by the company administrator inviting the user with the Farm Manager title, not by a per-application approval page. A refused refresh token moves the connection to `NeedsReconnect` exactly as for Deere. Access tokens last one hour in production and six hours in staging.

### Feeds

| `resource` | Reads | Writes | Checkpoint |
| --- | --- | --- | --- |
| `equipment` | `GET /equipment` (not paged; filtered to the selected company) | Equipment matched by provider link, then VIN as serial number; never duplicated. Brand codes (`CSAG`, `NHAG`, ...) become Case IH, New Holland and so on; `productLine` gives the type. | None |
| `boundaries` | `companies/{c}/growers`, `.../growers/{g}/farms`, `.../farms/{f}/fields`, `.../fields/{id}/boundaries`, then each `.../boundaries/{id}` (GeoJSON) | One geospatial import preview per field. OUTER boundaries are polygons, INNER boundaries (passable or not) are holes; area is outer minus inner, converted from m². Each feature carries the CNH field id as `externalReference`. Never applied automatically. | Grower, farm and field position |
| `fieldOperations` | `companies/{c}/operationsByVehicle` with `startDate`, `endDate`, `pageNumber`, `pageSize=100` | An `Import` `IsoXml` task file per planting/seeding, application (spraying, fertilising, spreading), harvest or tillage operation, in `Received`, for the task 13 review and apply. The operation's vehicle (VIN) is matched or created as equipment. Other types, deletions and operations without a field are skipped. | Window (`since`, window start and end) and page |
| `telemetry` | ISO 15143-3 fleet snapshot `GET /Fleet/{page}` (XML) | Machinery telemetry: location, cumulative operating hours, fuel remaining (%), linked by VIN. A machine not on the farm is rejected (`equipment_missing`). | Next link |

Optional feed keys: `maxRequests`; for `fieldOperations` also `initialDays`, `windowDays`, `lookbackDays` (as for Deere) and `readFiles` (default true). CNH's operation list carries only type, crop, times, fields, vehicle and the operation's file. With `readFiles`, ISOXML files are downloaded (`companies/{c}/files/{fileId}/download`) and read with the task 13 reader for worked area (DDI 0074) and product totals (DDIs 0050 to 0052) by the same rules as the task 13 preview; the rate is total divided by area. CN1 files are CNH's own format and are not read: those operations are staged with time, field and vehicle and a warning. ISOXML totals kept only in binary time logs are not read either. Operations that name several fields are staged against the first, with a warning.

The fleet snapshot is not company-scoped: it lists every vehicle the user can see, and vehicles from other companies are rejected as `equipment_missing` unless the farm has them. Telemetry needs the machine owner to have accepted CNH's telemetry EULA for the VIN; otherwise CNH answers 403.

### ISO 15143-3 telemetry (shared)

Both machinery connectors use `Iso15143FleetReader` and `Iso15143TelemetryMapper` (`Infrastructure/Integrations/Machinery`). The reader accepts the standard's XML (CNH) and its JSON rendering (Deere), matching element names without namespace or case. The mapper takes the latest reading time as the observation time, drops out-of-range coordinates, negative hours and fuel outside 0 to 100 %, and keys records as `aemp:{serial}:{time}` so a repeated snapshot never creates a second record.

### Pushing a work order

`POST .../connections/{id}/task-files/{taskFileId}/deliveries` uploads the exported TASKDATA archive to `POST companies/{c}/files` (multipart, `fileType=ISOXML`) and marks the task file `Delivered` with CNH's file id. Limitation: CNH holds ISOXML uploads in the "Uploaded" state until a user processes the file in the FieldOps portal; only then can it be sent to a vehicle. The API's direct route, `POST companies/{c}/vehicles/{VIN}/prescriptionFile`, accepts only shapefile prescriptions with CNH season, activity type, product and unit ids, which MurimiOS does not produce, so it is not used. Upload is available to every FieldOps company the user manages; no account type was found that accepts ISOXML straight to a vehicle.

### Rate limits and errors

CNH allows 120 calls per second per subscription and answers 429 with `Retry-After`. Each job also has a request budget. A 401 refreshes the token once; a short 429 is waited out once, otherwise `cnh_rate_limited` (retriable). 403 (`cnh_access_denied`) usually means the user lacks the Farm Manager title on the company or the VIN's telemetry EULA is not accepted, and is not retried. 5xx, 408 and 425 are retried. The client only calls `api-data.cnh.com` hosts (or the configured base URL) so the token and subscription key never leave CNH. Logs name the connection, operation and status only.

CNH also offers webhooks (Azure Event Grid subscriptions per company for Field, Boundary, Operation and File changes, with a validation handshake and a shared token in each body). They are not used yet: the connector polls, and a webhook could later trigger an early poll.

### Before production (owner actions)

1. Register a company (company-domain email; Gmail and Hotmail are refused) and an application on the CNH Developer Portal, accept the terms, set the callback URL, and note the staging client id, secret and subscription key.
2. Create a staging FieldOps account with a user holding the Farm Manager title, log in to the staging FieldOps portal once, and load fields, a vehicle and operations (CNH's sample files at github.com/CNHIndustrial/AgronomicSamples help). Check the field names this connector reads against real responses, especially the equipment `brand` codes, `operationsByVehicle` operation type names, the boundary GeoJSON shape and the XML fleet snapshot.
3. Ask CNH to promote the application to production. Promotion issues new credentials and a new subscription key.
4. Switch `ApiBaseUrl`, `Audience`, `Connection` and the OAuth endpoints to the production values above and set the production secrets.

## Operations and security

- The API runtime and worker use the least-privilege application database role. Cross-tenant MQTT discovery returns only opaque IDs and version stamps; each full configuration is subsequently loaded under that tenant's row-level-security context.
- Updating a connection, feed, or credential version restarts its subscription automatically. Disabling any of them removes the live subscription during discovery.
- TLS defaults to enabled. Plaintext MQTT must be explicitly configured and should be limited to isolated development networks.
- Health, ingestion jobs, attempts, feed freshness, raw records, outbox events, and dead letters provide the operational audit trail. Use replay only after correcting a permanent mapping or provider-data problem.
- Provider-specific production onboarding still requires endpoint contracts, credentials, data-processing terms, representative payload fixtures, and a live smoke test in the target provider account.
