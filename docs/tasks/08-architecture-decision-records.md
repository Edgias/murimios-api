# 08. Architecture decision records

Size: M. Migration: no. Depends on: none. Documentation only.

## Goal

Create the ADR collection the engineering plan asked for, recording what the
code actually does today so later work stops re-arguing settled points.

## Context

`docs/requirements/agri-platform-engineering-plan.md` lists a nine-ADR backlog.
None was ever written (status D030). The mobile ADR is settled by the owner:
Angular PWA. Several other choices are already embodied in code.

## Deliverable

`docs/adr/README.md` (index and template) plus one file per decision,
`docs/adr/NNNN-title.md`, each with Status, Context, Decision, Consequences and
"Evidence in code" (file paths). Write at least:

1. Module shape: clean architecture with vertical slices and Dispatcher.
2. Tenant isolation: shared schema with forced row-level security, plus
   dedicated-database placement and routing.
3. Offline sync: intent/command log, idempotency, gap handling, conflicts.
4. Geometry and boundary versioning with PostGIS.
5. Time-series storage: native PostgreSQL range partitions instead of
   TimescaleDB.
6. Coordination and caching: PostgreSQL leases and quota counters instead of
   Redis.
7. EPCIS event model and CBV mapping.
8. Data-driven compliance: versioned standard packs and evaluators.
9. Analytics warehouse in PostgreSQL and the thresholds that would justify
   moving it.
10. Client: Angular PWA instead of MAUI.
11. Legacy endpoints and the MediatR exception.

## Rules

- Describe the as-built state from the code. Verify each statement by reading
  the files you cite.
- Status is `Accepted` only for decisions the owner has explicitly made (10, and
  the namespace and Dispatcher choice in 1). ADRs 5 and 6 deviate from the
  original requirements: mark them `Proposed`, state the deviation plainly, give
  the measured or reasoned trade-off, and say what evidence would reverse the
  recommendation. Everything else is `Proposed (as built)`.
- No code changes.

## Acceptance criteria

- Every ADR cites real paths that exist.
- `AGENTS.md`, the gap audit "Delivery and decisions" section and `status.json`
  D013 and D030 link to the ADR folder.
