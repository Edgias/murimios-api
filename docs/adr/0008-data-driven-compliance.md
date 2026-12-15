# 0008. Compliance: versioned standard packs with registered evaluators

- Status: Proposed (as built)
- Date: 2026-12-14
- Related tasks: [23](../tasks/23-us-fsma-204-pack.md) adds a US pack;
  [26](../tasks/26-africa-market-requirements.md) researches African requirements.

## Context

Farms must show compliance with many schemes (GLOBALG.A.P., HACCP, ISO 9001,
EUDR, and national rules in each launch market). Schemes publish new versions
regularly. The engineering plan warned that hard-coding rules turns every new
standard into a release, and asked for standards modelled as data with
registered evaluators.

## Decision

- **Standards are data.** A `ComplianceStandardVersion` is a tenant-owned,
  versioned record (series, code, scheme, version label, revision, effective
  dates, jurisdiction, source link) with a `Draft`, `Published`, `Retired`
  lifecycle. It owns `ComplianceControlPoint`s (weight, critical flag,
  applicability) and `ComplianceEvidenceRequirement`s (evidence type, minimum
  count, maximum age).
- **Packs ship curated content.** `ComplianceStandardPackCatalog` holds
  built-in packs, each with a manifest SHA-256: GLOBALG.A.P. IFA v6 Smart
  (fruit and vegetables), Codex HACCP (CXC 1-1969, 2022), ISO 9001:2015 with
  Amendment 1:2024, EUDR (Regulation 2023/1115), and since task 23 the FDA Food
  Traceability Rule (FSMA 204, 21 CFR 1 subpart S) and USDA Harmonized GAP 3.1. Installing a pack creates
  the standard rows in the tenant; reinstalling the same manifest is a no-op,
  so a changed pack arrives as a new version beside the old one.
- **Tenants can author their own standards** through the create, add-control and
  add-requirement endpoints, and evaluate controls by hand.
- **Evaluators are keyed, not hard-wired to a standard.** Each control names an
  `EvaluatorKey` and version. `ComplianceEvaluationEngine` maps keys to checks
  over operational data: `farm.fields.boundaries`, `crop.operations.records`,
  `inputs.traceability`, `harvest.traceability`, `evidence.minimum`,
  `quality.objectives`, `corrective.actions.controlled` and five `eudr.*`
  checks, plus six `fsma204.*` checks that read one shared Key Data Element
  builder (`src/Application/Common/Traceability/Fsma204`), which the FSMA 204
  sortable spreadsheet export also uses. Several standards reuse the same evaluator with different evidence
  rules. An unknown key fails loudly.
- **Outcomes are records.** Assessments store per-control evaluations, findings,
  corrective actions and waivers. Audit packs are generated, signed and
  exported from them.

## Consequences

- A new version of an existing scheme, or a new scheme built from existing
  checks, is data: a pack entry or a tenant-authored standard.
- A genuinely new kind of check still needs code: a new key in the engine's
  `switch`. The "registry" is that `switch`, not a plug-in mechanism. If the
  number of evaluators grows past about twenty, move each into its own class
  behind an interface resolved by key.
- Built-in packs live in C#, so changing pack content still needs a deployment.
  Moving pack manifests to versioned JSON files would separate content releases
  from code releases.
- The packs are readiness checks, not certification. External scheme reviews
  stay outside the codebase (status D016).

## Evidence in code

- `src/Domain/ComplianceStandardVersion/ComplianceStandardVersion.cs`, `src/Domain/ComplianceStandardVersion/ComplianceStandardStatus.cs`, `src/Domain/ComplianceStandardVersion/ComplianceControlPoint.cs`, `src/Domain/ComplianceStandardVersion/ComplianceEvidenceRequirement.cs`
- `src/Application/Common/Compliance/ComplianceStandardPackCatalog.cs` - the six built-in packs.
- `src/Application/Common/Compliance/ComplianceStandardPack.cs` - manifest hash.
- `src/Application/Common/Compliance/ComplianceStandardPackInstaller.cs` - idempotent install by pack key and manifest hash.
- `src/Application/Common/Compliance/ComplianceEvaluationEngine.cs` - evaluator keys.
- `src/Application/Compliance/` - standard, control, requirement, assessment, finding and waiver use cases.
- `src/Infrastructure/DependencyInjection/ComplianceServiceCollectionExtensions.cs`
- `src/Infrastructure/Storage/Compliance/ComplianceAuditPackGenerator.cs`
- `tests/Infrastructure.IntegrationTests/ComplianceStandardPackTests.cs`, `tests/Infrastructure.IntegrationTests/ComplianceWorkflowTests.cs`
