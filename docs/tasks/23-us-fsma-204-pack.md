# 23. United States traceability and compliance pack

Size: M. Migration: no (expected). Depends on: 01.

Owner decision, 14 December 2026: launch markets are the USA, the EU and
Africa. EU coverage exists (GlobalG.A.P., HACCP, ISO, EUDR packs and an EU
pesticide data adapter). Nothing is specific to the United States.

## Goal

A US grower or packer can assess readiness against the FDA Food Traceability
Rule (FSMA section 204) and produce the records it requires from data already
in MurimiOS.

## Context

- Standard packs are version-controlled data:
  `src/Application/Common/Compliance/ComplianceStandardPackCatalog.cs`,
  `ComplianceStandardPack.cs`, `StandardPackJson.cs`, installer and
  `ComplianceEvaluationEngine.cs`. Add a pack; do not write a parallel engine.
- Traceability data: harvest lots, storage lots, deliveries, transformations
  and EPCIS capture and query (`src/Application/Traceability`,
  `src/Application/Epcis`).
- The rule defines Critical Tracking Events and Key Data Elements for foods on
  the Food Traceability List, a traceability lot code, and an electronic
  sortable spreadsheet to be provided to the FDA on request. Work from the
  current text and FDA guidance, and record the version and date you used. The
  compliance date has been subject to change; state what you found.

## Requirements

1. A `fsma-204` standard pack with requirements and controls for each Critical
   Tracking Event relevant to MurimiOS users: harvesting, cooling, initial
   packing, shipping, receiving and transformation, each listing its Key Data
   Elements.
2. Automated evaluators where the data exists: for each event of a lot, are the
   required elements present? Missing elements produce findings through the
   existing findings and corrective-action workflow.
3. A mapping document from each Key Data Element to the MurimiOS field that
   supplies it, and a list of elements that have no home yet. Add missing
   fields only where they are small additions to existing aggregates; anything
   larger is reported, not built, and makes this a migration task.
4. An export use case that produces the sortable spreadsheet (CSV) for a
   product and date range, through the existing export audit trail.
5. Traceability lot codes: confirm existing lot identifiers satisfy the rule's
   expectations or document the gap.
6. A second, smaller pack for USDA Harmonized GAP if its checklist can be
   represented with the existing control types; otherwise leave it and say why.

## Tests

- Pack load and version tests in the style of
  `tests/Infrastructure.IntegrationTests/ComplianceStandardPackTests.cs`.
- Evaluator tests: complete lot passes, each missing element is reported.
- Export shape test against the column list in the guidance.

## Scope limits

- This is a readiness aid, not legal certification. Say so in the pack
  description, as the existing packs do.
- No US livestock traceability (animal disease traceability, veterinary
  inspection certificates) and no US pesticide label data; both are listed as
  open in the index.
- No Africa-specific packs until the owner names the countries.

## Acceptance criteria

- The pack installs through the existing install endpoint and appears in the
  pack list.
- Gap audit "Compliance/EUDR" row and `status.json` D015 updated.
