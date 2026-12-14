# Architecture decision records

This folder records the architecture decisions for the MurimiOS backend. Each
record describes what the code does today and why, so later work does not
re-argue settled points. Records were first written on 14 December 2026 (task
[08](../tasks/08-architecture-decision-records.md)) from the code on `master`
after the .NET 11 upgrade; every "Evidence in code" path was checked to exist
at that time.

The original nine-item ADR backlog is in section 17 of
[`../requirements/agri-platform-engineering-plan.md`](../requirements/agri-platform-engineering-plan.md).
Where the as-built design differs from that plan, the record says so.

## Status values

| Status | Meaning |
| --- | --- |
| `Accepted` | The owner has explicitly made this decision. |
| `Accepted, implementation pending` | The owner has decided; the code does not do it yet. The record links the task that will. |
| `Proposed (as built)` | The code already works this way, but the owner has not formally accepted it. Accept, amend or supersede it with a new record. |
| `Superseded by NNNN` | Replaced by a later record. Keep the file; do not delete it. |

## Index

| # | Decision | Status |
| --- | --- | --- |
| [0001](0001-clean-architecture-vertical-slices.md) | Module shape: clean architecture, vertical slices and Dispatcher | Accepted (namespace and Dispatcher); Proposed (as built) for the rest |
| [0002](0002-tenant-isolation.md) | Tenant isolation: shared schema with forced row-level security, plus dedicated-database placement | Proposed (as built) |
| [0003](0003-offline-sync-command-log.md) | Offline sync: intent command log, idempotency, gaps and rejections | Proposed (as built) |
| [0004](0004-geometry-and-boundary-versioning.md) | Geometry and boundary versioning with PostGIS | Proposed (as built) |
| [0005](0005-time-series-postgresql-partitions.md) | Time-series storage: native PostgreSQL range partitions instead of TimescaleDB | Accepted |
| [0006](0006-coordination-and-quotas-in-postgresql.md) | Coordination and quotas: PostgreSQL leases and counters instead of Redis | Accepted |
| [0007](0007-epcis-event-model.md) | Traceability: EPCIS 2.0 event model and CBV mapping | Proposed (as built) |
| [0008](0008-data-driven-compliance.md) | Compliance: versioned standard packs with registered evaluators | Proposed (as built) |
| [0009](0009-analytics-warehouse-in-postgresql.md) | Analytics warehouse in PostgreSQL and the thresholds for moving it | Proposed (as built) |
| [0010](0010-client-angular-pwa.md) | Client: Angular PWA instead of MAUI | Accepted |
| [0011](0011-delete-legacy-endpoints.md) | Legacy endpoints are deleted | Accepted, implementation pending |
| [0012](0012-identity-aspnet-core-identity.md) | Identity: ASP.NET Core Identity hosted by MurimiOS | Accepted, implementation pending |
| [0013](0013-payments-provider-port-stripe-first.md) | Payments: provider-neutral port, Stripe first, per-country providers for Africa | Accepted, implementation pending |
| [0014](0014-accounting-and-machinery-integrations.md) | Integrations: QuickBooks Online first; John Deere, CNH, then agrirouter | Accepted, implementation pending |
| [0015](0015-hosting-single-digitalocean-droplet.md) | Hosting: a single DigitalOcean droplet | Accepted, implementation pending |
| [0016](0016-launch-markets.md) | Launch markets: the USA, the EU and seven African countries | Accepted |

## Writing a new record

1. Copy the template below to `NNNN-short-title.md`, using the next free number.
   Numbers are never reused.
2. Describe the code as it is, and cite real paths. Read every file you cite.
3. A decision the owner has not made is `Proposed`. Do not mark it `Accepted`
   on an agent's say-so.
4. To change a decision, write a new record and set the old one to
   `Superseded by NNNN`. Small factual corrections (a moved file) can be edited
   in place.
5. Add the record to the index above.

## Template

```markdown
# NNNN. Title

- Status: Proposed | Accepted | Accepted, implementation pending | Superseded by NNNN
- Date: YYYY-MM-DD
- Related tasks: links to docs/tasks/ briefs, if any

## Context

What forces are at play, what the original requirements asked for, and what
problem the decision answers.

## Decision

What we do. Use present tense for as-built decisions.

## Consequences

What becomes easier, what becomes harder, what we give up, and what would make
us revisit the decision.

## Evidence in code

- `path/to/file` - what it shows.
```
