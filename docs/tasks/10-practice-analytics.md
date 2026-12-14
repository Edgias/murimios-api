# 10. Practice-based analytics comparison

Size: M. Migration: yes (expected). Depends on: 01.

## Goal

Users can compare outcomes (yield, cost, margin) by management practice, for
example tillage type, irrigation method, planting window or input programme,
the same way they can already compare by crop and variety. The original brief
asks for insight into "best performing fields, varieties and practices"; only
the first two exist.

## Context

- `src/Application/Analytics/CropComparison/CropComparisonHandler.cs` groups
  `AnalyticsFact` rows by crop and variety.
- Facts are produced by
  `src/Infrastructure/BackgroundJobs/Analytics/AnalyticsProjectionEngine.cs`;
  the fact type is `src/Domain/AnalyticsProjectionRun/AnalyticsFact.cs`.
- Operations are recorded as `src/Domain/FieldOperationRecord` with a free-text
  `OperationType`. There is no structured notion of a practice yet. Read the
  crop production and work order domains before designing.

## Requirements

1. Define a small, versioned practice taxonomy as reference data (category and
   code), seeded with a starter set covering tillage, irrigation, establishment
   method and crop protection approach. Tenants can add their own codes.
2. A crop zone (per season) can be tagged with practices, either explicitly
   through a use case or derived from recorded operations by a documented,
   deterministic mapping. Prefer explicit tagging with derivation as a
   suggestion; do not guess silently.
3. The projection engine carries practice as a dimension so facts can be grouped
   by it. Existing facts and the dimension-snapshot history must remain valid;
   projections are revisioned, so add the dimension in a new revision instead of
   rewriting old facts.
4. A `PracticeComparison` query under Analytics mirroring `CropComparison`:
   metric code, date range, optional farm, optional crop filter, grouped by
   practice, returning count, average, minimum and maximum, respecting
   organisation scope exactly as `CropComparison` does.
5. Groups with fewer than a configurable minimum number of crop zones are
   returned flagged as low-sample rather than hidden or presented as reliable.

## Tests

- Projection tests in `tests/Infrastructure.IntegrationTests/AnalyticsTests.cs`
  style, including that an untagged zone lands in an explicit "unspecified"
  group.
- Scope test: a user restricted to one farm never sees another farm's facts.
- One database case in `AnalyticsEndToEndTests.cs`.

## Scope limits

- No statistical modelling, significance testing or model training.
- No benchmark (cross-tenant) practice comparison.
- Write the new handler in readable multi-line form; do not copy the one-line
  style of the existing handler.

## Acceptance criteria

- Existing analytics tests pass unchanged.
- OpenAPI baseline diff contains only the new routes.
- Gap audit "Analytics" row and `status.json` D011 updated; model calibration
  and drift monitoring stay listed as open.
