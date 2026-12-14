# 0003. Offline sync: intent command log, idempotency, gaps and rejections

- Status: Proposed (as built)
- Date: 2026-12-14

## Context

Farm and livestock work happens where there is no signal. The engineering plan
asked for an ADR choosing between an intent queue and state replication, with a
conflict-policy taxonomy, and set budgets of under 2 s p95 for a 100-command
push and under 1 s p95 for a 500-row pull. The client is the Angular PWA
([0010](0010-client-angular-pwa.md)).

## Decision

**Intent queue, not state replication.** The device records what the user did
as typed commands and sends them later. The server never accepts a client's
copy of an entity's state.

Push (`POST /sync/push`):

- A batch carries a `DeviceId` and up to 100 command envelopes. Each envelope
  has a `CommandId`, a per-device `Sequence`, a `Type`, a `SchemaVersion`, a
  `CapturedAt` time and a JSON payload.
- Supported types: `RecordFieldOperation`, `RecordCropZoneOperation`,
  `ApplyInputToCropZone`, `RecordHarvestLot`, `RecordLivestockMeasurement`,
  `RecordLivestockTreatment`, `RecordLivestockMovement`,
  `RecordLivestockHealthEvent`, `AllocateLivestockFeed`, `StartWorkOrder` and
  `CompleteWorkOrder`. Only schema version 1 exists.
- **Idempotency.** Every processed command is written to `sync.command_log`
  keyed by `CommandId`, with a unique index on tenant, device and sequence. A
  replayed command id returns its original result. A replay that changes the
  device or sequence of a known id is rejected as `idempotency_mismatch`.
- **Gaps.** Sequences per device must be contiguous. The server computes the
  next expected sequence; if a batch skips one, the whole batch is refused with
  `409 Conflict` and a `SyncGapResponse` giving the expected sequence, so the
  client resends from there.
- **Per-command outcome.** Each new command runs inside its own savepoint in
  one transaction. A command either applies (the log records the resulting
  entity id) or is rejected with a stable error code and its changes rolled
  back, without stopping the rest of the batch. Rejections are logged too, so
  they are idempotent as well.

Pull (`GET /sync/pull?checkpoint=`):

- Handlers that change data a device needs append a row to `sync.change_log`
  with a monotonically increasing id. Clients page through changes after their
  checkpoint (200 by default, 500 at most), filtered by organisation scope.

**Conflict policy.** There is no merge. Conflicts are resolved by
re-validating each intent against current server state when it arrives:

| Class | Example codes | Client action |
| --- | --- | --- |
| Target missing or out of scope | `field_not_found`, `subject_not_found`, `work_order_not_found`, `crop_zone_not_found` | Show in a conflict inbox; user re-targets or discards. |
| Stock no longer sufficient | `insufficient_stock`, `insufficient_feed_stock`, `insufficient_medicine_stock`, `stock_expired`, `medicine_expired` | Same. |
| Invalid state transition or ordering | `invalid_work_order_transition`, `movement_out_of_order`, `livestock_lifecycle_closed`, `work_order_not_assigned` | Same. |
| Malformed or unsupported | `invalid_payload`, `unknown_command`, `unsupported_schema`, `validation_failed` | Client bug; report it. |

Occurred and recorded times are both kept: the payload carries when it
happened, the log carries `CapturedAt` and `ProcessedAt`.

## Consequences

- No last-writer-wins data loss, and every offline action has an auditable
  outcome.
- Every offline-capable feature needs a new command type, a payload record and a
  branch in `SyncCommandProcessor`. That file is already about 900 lines; split
  it by command type before it grows much further.
- A rejected command needs a human. The PWA's conflict inbox is not finished
  (see `docs/requirements/planning-requests.md`).
- `sync.change_log` grows without bound; no retention or compaction exists yet.
- Changing a payload shape needs a new schema version and support for the old
  one while devices upgrade.

## Evidence in code

- `src/Application/Sync/PostSyncPush/SyncCommandProcessor.cs` - batch rules, idempotency, gap detection, savepoints and every rejection code.
- `src/Application/Sync/PostSyncPush/PostSyncPushHandler.cs` - maps a gap to `409 Conflict`.
- `src/Application/Sync/PostSyncPush/SyncCommandEnvelope.cs`, `src/Application/Sync/PostSyncPush/SyncGapResponse.cs`
- `src/Application/Sync/GetSyncPull/GetSyncPullHandler.cs` - checkpoint paging and scope filter.
- `src/Domain/SyncClient/SyncCommandLog.cs`, `src/Domain/SyncClient/SyncChange.cs`, `src/Domain/SyncClient/SyncCommandStatus.cs`
- `src/Infrastructure/Data/Config/SyncClient/SyncCommandLogConfiguration.cs` - unique `(tenant_id, device_id, sequence)`.
- `src/Infrastructure/Data/Config/SyncClient/SyncChangeConfiguration.cs`
- `src/API/Endpoints/Sync/PostSyncPush/PostSyncPushEndpoint.cs`, `src/API/Endpoints/Sync/GetSyncPull/GetSyncPullEndpoint.cs`
