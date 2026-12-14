# 20. John Deere Operations Center connector

Size: L. Migration: maybe. Depends on: 07, 13.

Owner decision, 14 December 2026: start machinery integrations with the vendors
most used in the USA and the EU. John Deere is the first because its Operations
Center is the most widely used farm machinery data platform in both regions.
That ranking is the planner's judgement, not a measured market figure. CNH
(Case IH, New Holland) follows in task 21. agrirouter, the vendor-neutral
exchange used by CLAAS, AGCO brands and many European implement makers, is the
suggested third connector and has no brief yet.

## Goal

A tenant can connect a John Deere Operations Center organisation and have
equipment, field boundaries, completed field operations and machine telemetry
flow into MurimiOS, and can send a planned work order to the Operations Center.

## Context

- Provider framework and worker: as described in task 19.
- `CanonicalMachineryRestAdapter` is generic and inbound only.
- Targets in MurimiOS: `EquipmentAsset`, `MachineryTelemetryRecord`
  (`IngestTelemetry`), farm fields and boundary versions, operation records,
  and the task-file handling from task 13.
- Deere's developer portal (developer.deere.com) uses three-legged OAuth 2 and
  applies per-application limits on connected organisations and monthly calls
  until an application is approved for production. Read the current terms and
  API documentation; do not rely on memory for endpoints or limits.

## Requirements

1. OAuth 2 connection with organisation selection, token refresh and a "needs
   reconnect" state, reusing the connection pattern from task 19. If task 19
   has not produced a shared OAuth helper, extract one here.
2. Pull, incrementally and paginated:
   - machines and implements into equipment, matched by serial number or VIN
     and never duplicated;
   - field boundaries, offered as a geospatial import preview and never applied
     automatically, so a user confirms matches to existing fields;
   - completed field operations (seeding, application, harvest, tillage) with
     area, product, rate and totals, converted to canonical units and staged
     for review like an imported task in task 13;
   - machine telemetry (location, engine hours, fuel) into telemetry records.
3. Push: an approved work order with its field boundary and prescription or
   rate as a work plan or file transfer, tracked as an export task file.
4. All pulled records keep the provider id and a source label so re-syncs are
   idempotent and corrections do not duplicate.
5. Stay inside the documented rate limits with backoff, and make the polling
   schedule configurable per feed. Prefer the provider's event or webhook
   mechanism where the documentation offers one.
6. Units and coordinate systems are converted at the adapter boundary; nothing
   provider-specific leaks into Application.

## Tests

- Recorded-fixture adapter tests with a fake HTTP handler: pagination, token
  refresh, rate limiting, duplicate delivery.
- Mapping tests for each operation type and unit conversion.
- Idempotent re-sync of the same window.

## Scope limits

- No calls to Deere from automated tests.
- No prescription authoring; MurimiOS sends what a work order already holds.
- Production approval of the application with Deere is the owner's step and is
  outside this task. Document what the owner must submit.

## Acceptance criteria

- With fixtures, one sync creates equipment, a boundary preview, staged
  operations and telemetry, and a second sync creates nothing new.
- OpenAPI baseline diff contains only connection and review routes.
- `docs/connected-provider-configuration.md` documents setup and limits.
- Gap audit "Machinery, sensors and ERP" row and `status.json` D014 updated.
