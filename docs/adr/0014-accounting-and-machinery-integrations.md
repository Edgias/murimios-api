# 0014. Integrations: QuickBooks Online first; John Deere, CNH, then agrirouter

- Status: Accepted, implementation pending (owner decisions, 14 December 2026).
  Implementation is [task 19](../tasks/19-quickbooks-connector.md) (QuickBooks
  Online), [task 20](../tasks/20-john-deere-operations-center.md) (John Deere)
  and [task 21](../tasks/21-cnh-fieldops.md) (CNH). agrirouter has no brief yet.
- Date: 2026-12-14

## Context

Farms keep their books in an accounting package and run machines whose
manufacturers hold field boundaries, operations and telemetry. The engineering
plan warned that telematics integrations can consume a quarter, and advised
file-based exchange until a customer funds a live link. A generic provider
framework exists (connections, feeds, protected credentials, rotation,
scheduled ingestion with leases), with three canonical inbound-only adapters
(accounting, ERP, machinery) that speak a MurimiOS-defined JSON shape rather
than any vendor's API.

## Decision

- **Accounting: QuickBooks Online first.** Connect a company with OAuth 2.0,
  pull the chart of accounts and posted transactions for reconciliation, and
  push approved production-cost journals back. QuickBooks Desktop is out of
  scope. Other accounting packages follow the same adapter pattern later.
- **Machinery: the most used vendors in the USA and the EU first**, in this
  order: John Deere Operations Center, then CNH FieldOps (Case IH and New
  Holland), then agrirouter for the mixed-fleet long tail. Each brings in
  equipment, field boundaries, completed operations and telemetry, and can
  send planned work.
- **Every vendor is an adapter on the existing provider framework.** Vendor
  code implements `IProviderAdapter`, stores credentials through
  `IIntegrationCredentialProtector`, runs through the scheduled-ingestion
  worker, and maps into existing aggregates (`EquipmentAsset`,
  `MachineryTelemetryRecord`, boundary versions per
  [0004](0004-geometry-and-boundary-versioning.md), operation records). The
  canonical adapters are the shape to follow, not a base class to bend.
- No two-way ERP beyond QuickBooks is chosen.

## Consequences

- One integration framework, so each new vendor is mostly mapping work.
- Vendor programmes gate production use: Deere limits connected organisations
  and calls until an application is approved, and similar programmes apply to
  CNH and Intuit. Approval lead time is outside our control.
- Machinery task exchange depends on ISOXML support (task 13).
- These adapters run in the worker, so tenants on a dedicated database get them
  only after tasks 06 and 07 ([0002](0002-tenant-isolation.md)).

## Evidence in code

What exists today, which tasks 19 to 21 build on:

- `src/Application/Common/Abstractions/IProviderAdapter.cs`
- `src/Infrastructure/Integrations/CanonicalRestAdapters.cs` - `CanonicalAccountingRestAdapter`, `CanonicalErpRestAdapter`, `CanonicalMachineryRestAdapter`.
- `src/Application/ProviderIntegration/` - connections, feeds, credentials, rotation, job claiming.
- `src/Domain/IntegrationConnection/IntegrationConnection.cs`, `src/Domain/IntegrationFeed/IntegrationFeed.cs`, `src/Domain/IngestionJob/IngestionJob.cs`
- `src/Infrastructure/Identity/IntegrationCredentialProtector.cs`
- `src/Infrastructure/Integrations/ScheduledIngestionStore.cs`, `src/Worker/ProviderIngestionWorker.cs`
- `src/Application/Finance/ImportAccounting/`, `src/Application/Finance/ReconcileAccounting/`, `src/Domain/AccountingImportBatch/AccountingImportBatch.cs`, `src/Domain/AccountingReconciliation/AccountingReconciliation.cs`
- `src/Domain/EquipmentAsset/EquipmentAsset.cs`, `src/Domain/MachineryTelemetryRecord/MachineryTelemetryRecord.cs`, `src/Domain/MachineryTaskFile/MachineryTaskFile.cs`
- `docs/connected-provider-configuration.md`
