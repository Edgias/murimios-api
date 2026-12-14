# 13. ISOXML task data import and export

Size: L. Migration: yes. Depends on: 12 (shared import parsing conventions).

## Goal

The platform can read an ISO 11783-10 TASKDATA set from a machine and turn it
into reviewed operation records, and can produce a TASKDATA set from a work
order for a machine to execute. Today a task file is only a tracked upload with
a status.

## Context

- `src/Domain/MachineryTaskFile/MachineryTaskFile.cs`: status moves
  received, validated, applied or delivered, rejected. Nothing inspects the
  file content.
- Use cases: `src/Application/ConnectedAgriculture/CreateTaskFile`,
  `ChangeTaskFile`, `ListTaskFiles`.
- Boundary import already parses ISOXML partfield geometry in
  `GeospatialImportParser`; reuse its XML reading approach.
- Work orders: `src/Application/WorkOrder`; operations:
  `src/Domain/FieldOperationRecord`.
- Media is stored through `IMediaStorage`; uploads are malware-scanned.

## Requirements

Import (machine to platform):

1. Parse `TASKDATA.XML` from the stored archive: tasks (TSK), partfields (PFD),
   products (PDT), product allocations, time records (TIM) and totals from the
   data log values where present. Binary time-log files (`TLG*.BIN`) are out of
   scope for the first version; record that they were present and skipped.
2. Produce a preview: each task with matched field (by existing external
   reference or geometry overlap), product, quantity with unit, start and end
   time, and a list of anything that could not be matched.
3. Applying the preview creates operation records through the existing
   operation-recording path so audit, outbox and inventory effects happen as
   they do for manual entry. Applying is idempotent per task file and task id.
4. Nothing is applied without an explicit apply call. Unmatched items block the
   affected task only.

Export (platform to machine):

5. Generate a valid TASKDATA archive for an approved work order: partfield
   geometry, product and planned rate, task identity linked back to the work
   order. Store it through `IMediaStorage` and track it as an export task file.
6. Marking an export delivered remains a manual or adapter-driven transition.

General:

7. XML parsing is hardened: DTD processing off, external entities off, size and
   depth limits.
8. `MachineryTaskFormat.Adapt`, `Vendor`, `GeoJson` and `Csv` keep today's
   metadata-only behaviour and are reported as "not interpreted".

## Tests

- Parser unit tests against small hand-written TASKDATA fixtures committed as
  test source (version 3 and version 4 headers).
- Round trip: export a work order, re-import the generated file, compare.
- Idempotency and unmatched-field cases.
- One database case for any new tables.

## Scope limits

- No vendor cloud APIs (those wait on an owner decision).
- No ADAPT framework dependency.

## Acceptance criteria

- OpenAPI baseline diff contains only new preview, apply and export routes.
- `docs/connected-provider-configuration.md` documents the supported subset.
- Gap audit "Machinery, sensors and ERP" and "Imports" rows and `status.json`
  D014 updated, with vendor and bidirectional ERP work still listed as open.
