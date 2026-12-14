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
11. Legacy endpoints: deleted (owner decision; task 05).
12. Identity: ASP.NET Core Identity hosted by MurimiOS (task 17).
13. Payments: provider-neutral port with Stripe as the first adapter (task 18).
14. Accounting and machinery integrations: QuickBooks first; John Deere, CNH,
    then agrirouter (tasks 19 to 21).
15. Hosting: a single DigitalOcean droplet, and what that implies for
    residency, backups and failover (task 22).
16. Launch markets: the USA, the EU and Africa.

## Rules

- Describe the as-built state from the code. Verify each statement by reading
  the files you cite.
- Status is `Accepted` for decisions the owner has explicitly made: 10 to 16,
  and the namespace and Dispatcher choice in 1. For 12 to 15 the decision is
  accepted while the implementation is pending; say so and link the task.
- ADRs 5 and 6: the owner's rule is "use TimescaleDB and Redis if they are
  free, otherwise PostgreSQL". Both are free to self-host, so record that rule,
  the as-built PostgreSQL approach, the licence facts, and the open
  confirmation described in the task index. Status `Proposed` until the owner
  confirms tasks 24 and 25 or defers them.
- Everything else is `Proposed (as built)`.
- No code changes.

## Acceptance criteria

- Every ADR cites real paths that exist.
- `AGENTS.md`, the gap audit "Delivery and decisions" section and `status.json`
  D013 and D030 link to the ADR folder.
