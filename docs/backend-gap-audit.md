# Backend status and unresolved requirements

Preserved 18 October 2026 from the planning conversation's corrected comparison
and current repository inspection. This qualifies the older broad completion
annotations in [the development plan](agri-platform-development-plan.md).
Code presence is not production acceptance; tests were not rerun for this move.

| Area | Present in source | Remaining work or explicit limit |
| --- | --- | --- |
| Central farm operations | Work orders, assignments, conflicts, reservations, approvals, correction history, calendar and offline work commands. | Fresh concurrency/load and device acceptance. No major feature omission was identified against the requested row. |
| Farm digital twin | Tenure history, infrastructure assets, boundary versions, soil zones/samples/lab results and map overview. | Launch taxonomies, lab/provider exchange and acceptance; no full client map workflow. |
| Advanced crop planning | Revisioned scenarios, allocations, operations/resources/budgets, approval and variance. | Rotation is approved/superseded plan history. A dedicated multi-season planner with crop-sequence constraints remains open. |
| Finance | Balanced allocations, labour/machinery costs, crop/herd profitability, company consolidation, eliminations and reconciliation. Tenant-recorded, append-only exchange rates (`/api/v1/finance/exchange-rates`); consolidation translates foreign-currency transactions at the latest current rate on or before each transaction date, stores each translation with its rate record, reports intercompany translation differences as separate lines and fails with `exchange_rate_missing` when a rate is absent. | No external rate provider (rates are entered through the API). Profitability reports do not translate. Select and implement a real accounting provider (QuickBooks, task 19). |
| Field intelligence | Weather/satellite/scouting, deterministic versioned risk rules, alerts/map layers/freshness; Open-Meteo and Sentinel Hub adapters. | Crop/jurisdiction specialist fixtures and additional providers. Deterministic pest/disease rules are not a comprehensive forecasting service. |
| Analytics | Scheduled/event-driven projections, crop/variety and management-practice comparisons (versioned practice taxonomy, explicit crop-zone tagging with derived suggestions, low-sample flags; see `docs/practice-analytics.md`), dashboards, governed benchmarks/models, lineage facts and dimension snapshots. | Warehouse is PostgreSQL; model training/calibration, drift monitoring and data acceptance remain. Practice comparison has no significance testing or cross-tenant benchmark. |
| Machinery, sensors and ERP | MQTT/The Things Stack, channels/telemetry, canonical REST connectors, task/document lifecycles and partition/lifecycle maintenance. ISOXML (ISO 11783-10 v3/v4) task data: import preview and idempotent apply into operation records and inventory, and TASKDATA export for approved work orders with link-list UUIDs (task 13). | Named vendor cloud integrations (John Deere, CNH and others) and bidirectional ERP/accounting synchronisation. ADAPT and vendor task formats stay metadata-only; binary ISOXML time logs (TLG) are not interpreted; delivery to a machine is a manual transition. |
| Time-series/cache | Native PostgreSQL range partitions, rollups/retention and database-coordinated leases/quotas. | TimescaleDB and Redis are not implemented. Owner accepted the PostgreSQL alternatives on 14 December 2026 ([ADR 0005](adr/0005-time-series-postgresql-partitions.md), [ADR 0006](adr/0006-coordination-and-quotas-in-postgresql.md)); the original requirement is superseded. Revisit only on the measured thresholds in those records. |
| Compliance/EUDR | Versioned standards/evaluators, assessments/findings/actions, readiness packs, controlled signed audit packs and internal DDS workflow/export. US packs (task 23): FDA FSMA 204 food traceability readiness with per-event Key Data Element evaluators and lot-code checks, the FDA sortable spreadsheet (CSV) export with an audit event, and a USDA Harmonized GAP 3.1 pack (general, field and harvest scopes). Pack install now works on PostgreSQL (content is written as a draft, then published). | Finite evaluator coverage, specialist/legal review and official/provider interchange validation. Internal DDS JSON/export is not proof of live regulator submission. FSMA 204 elements with no home (phones, structured addresses, packaging size and style, cooling events, structured recipients, EPCIS inbound receipts, Food Traceability List reference) are listed in `docs/compliance/fsma-204-kde-mapping.md` and need a migration task. |
| Supply network | Grants/access audits, invitations/hosted accounts/contracts/allocations/evidence, supplier risk, claim/detach and pricing/reconciliation. Opt-in email delivery of invitation and claim/detach links and of in-app notifications through a pluggable channel (Logging, SMTP), run by the Worker from the outbox, with a tenant-scoped delivery log, append-only status history and a dead-letter list endpoint (task 14). | A configured production SMTP account, PWA pages for the link paths, SMS/push channels, approved risk weights and enterprise index-price feeds. Portal UI remains deferred. |
| Traceability/EPCIS | Internal lineage/mass balance/recalls and EPCIS 2.0.1 capture/query/CBV serialization. | Official GS1 conformance and trading-partner identifier/master-data profiles. |
| Retail | Harvest-lot disclosure policy, tokens, public resolver, origin/quality/compliance/lineage and access logs. | Finished-product/livestock-product extension, branded consumer UX and edge/legal controls. |
| Livestock | Registry, treatments/withdrawals, reproduction, milk/grazing/rations, DLWG/FCR and initial ScotEID/ICAR ADE adapters. | Further jurisdiction/provider certification; FCR uses allocated feed rather than measured consumption. |
| Imports | GeoJSON/KML/Polygon Shapefile/ISOXML boundaries and seven CSV targets with preview/checkpoint/error handling. Shapefiles are reprojected to WGS84 from their `.prj` WKT (ProjNet; projected and geographic systems), the source CRS is recorded on the job, a missing `.prj` gives a `crs_assumed_wgs84` warning and a bad or unsupported one fails the job. `.dbf` attributes (code page from `.cpg` or the language driver) become feature properties; preview lists columns with samples and apply maps columns to field name and a new field external reference (task 12). | Datum shifts are applied only when the `.prj` carries TOWGS84 parameters; other datums import with a `datum_shift_not_applied` warning (no grid files). ISOXML task files are interpreted through the machinery task-file preview/apply routes (task 13); binary time logs and grids are skipped. |
| Public integrations | Scoped/rotatable public API credentials, selected read resources, signed webhooks/replay and protected credentials. | Public API is selected farm/harvest/trace/analytics reads, not every module/write workflow. |
| Enterprise | Delegated approvals, legal companies/eliminations, placement, routed API databases and executable tenant migration. | Every worker polls every configured database (tasks 06 and 07); ingestion, MQTT, analytics and lifecycle claims skip tenants not placed in that database, but outbox and webhook claims do not yet; provision databases externally; regional replication/failover and DR infrastructure are absent. The single-droplet topology (task 22) gives backup and restore only: no failover, no second region, no PITR. |
| SaaS/identity | Provider-neutral accounts/plans/entitlements/usage/billing records, quotas, session/device/recovery/MFA controls. MurimiOS-hosted ASP.NET Core Identity accounts (task 17): registration, email confirmation, lockout, TOTP and recovery codes, rotating refresh tokens tied to revocable sessions, recovery completion and first-owner invitation, with database-backed functional tests. | Payment processor, renewal/dunning, PWA token flow, hosted SMTP and link configuration, acceptance with real mailboxes and authenticator apps, and commercial acceptance. Enterprise OIDC is deferred. |
| Operations | Compose development services, health/telemetry code, deterministic seeding and GitHub Actions CI (build, default tests, migrations, model-drift check and database-backed tests on PostgreSQL/PostGIS). Single-droplet production deployment (task 22): non-root API/Worker/migrator images with health checks, `deploy/compose.prod.yaml` with Caddy TLS, ClamAV, RabbitMQ and PostGIS, migrations as a gating one-off step, tag-triggered GHCR release with approved SSH deploy and automatic rollback on failed health, droplet hardening script, 6-hourly gpg-encrypted backups of database and key ring to Spaces with retention, and a restore drill executed locally ([deployment](deployment.md)). | Not provided by this topology: failover, a second region, PITR (no WAL archiving; recovery point is the 6-hour backup interval). Still open: a run against a real droplet, WAF/security review, alerting rules, load validation and encrypting the Data Protection key ring at rest. |
| PWA | Angular shell, selected farm/crop/livestock workflows, offline command/media repository, sync and two shell tests. | Full module workflows, production identity, conflict inbox, maps/dashboards, storage/update UX and physical-device offline-week acceptance. Backend-first sequencing remains in effect. |
| Landing page/AI/ADRs | Original requirements are retained. No landing-page source existed. | Landing page is unimplemented; planned AI-assisted extraction/drafting/copilot remain unaccepted future work. The original ADR backlog is written in [docs/adr](adr/README.md). |

## Known unchanged backend issues

- Resolved December 2026 (task 05): the legacy endpoints, their Application
  slices, `MurimiOSDbContext`, legacy-only Domain aggregates and MediatR were
  deleted. The MediatR registration gap and the equipment/category naming
  collision no longer exist.
- Resolved December 2026 (task 04): the historical "expected one processed job,
  saw three" analytics failure came from tests asserting on the global return
  values of the analytics maintenance functions. Those functions sweep every
  tenant by design, and daily schedules and retention policies left by earlier
  runs against the same database come due again a day later. The tests now drain
  the global backlog as the worker does and assert only on their own tenant's
  rows. The maintenance store was correct and is unchanged.
- Some existing Infrastructure tests are in-memory or adapter tests; their project
  name does not establish real PostgreSQL coverage. Opt-in checks must be enabled.

## Delivery and decisions

Follow [the handoff](../NEW_MACHINE_HANDOFF.md) and
[status index](deliverables/status.json). The original development plan's phases
and engineering plan's M0–M4 milestones/exit budgets remain requirements, not
acceptance results. Architecture decisions are recorded in
[the ADR collection](adr/README.md) (14 December 2026): module shape, tenant
isolation and dedicated placement, intent sync, geometry versioning, PostgreSQL
time-series and coordination (accepted instead of TimescaleDB and Redis), EPCIS,
data-driven compliance, analytics growth thresholds, the Angular PWA, legacy
endpoint deletion, identity, payments, integrations, hosting and launch markets.
ADRs 1 to 4 and 7 to 9 are `Proposed (as built)` until the owner accepts them.
No production pipeline was found in this checkpoint.
