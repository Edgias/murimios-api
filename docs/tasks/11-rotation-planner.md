# 11. Multi-season rotation planner

Size: L. Migration: yes. Depends on: 01.

## Goal

A grower can define rotation rules and plan a crop sequence for a field across
several future seasons, and the system checks the sequence against those rules.
Today "rotation" is only a read-back of what past approved plans allocated.

## Context

- `src/Application/CropPlanning/GetRotation/GetRotationHandler.cs` lists
  approved and superseded plan allocations for a field, newest first. That is
  history, not planning.
- The crop planning feature (`src/Application/CropPlanning`, aggregate
  `src/Domain/CropPlan`) already has revisioned scenarios, allocations, budgets,
  approval and variance for a single season.
- Tests: `tests/Infrastructure.IntegrationTests/CropPlanningTests.cs`.

## Requirements

1. Rotation rules, tenant-owned and versioned, of at least these kinds:
   - minimum return interval for a crop or crop family on the same field
     (for example no brassica within four seasons);
   - forbidden direct succession (crop B may not follow crop A);
   - maximum consecutive seasons of the same crop;
   - required break or cover crop after a named crop.
   Crop family is reference data; add it where crops are catalogued.
2. A rotation plan: a named sequence of intended crops per field over two or
   more seasons, in draft and approved states, revisioned like `CropPlan`.
3. An evaluation use case that checks a rotation plan against the active rules
   and against actual history (approved plans and recorded crop zones) and
   returns every violation with the rule, field, seasons and crops involved.
   Violations are warnings or blocking according to the rule's severity.
4. Approval is refused while blocking violations exist.
5. When a single-season `CropPlan` is submitted, its allocations are evaluated
   against the same rules and the result is included in the response; blocking
   violations stop submission.
6. `GetRotation` keeps its current response shape. Add new routes; do not
   change the existing one.

## Design constraints

- Rule evaluation is a pure domain service with no database access, so it can
  be unit tested exhaustively in `tests/Domain.UnitTests`.
- Organisation scope and farm access checks match the existing planning
  handlers.
- This is a constraint checker, not an optimiser. Do not generate rotations
  automatically.

## Tests

- Domain unit tests for each rule kind, including boundary cases (interval
  exactly met, history gaps, fields with no history).
- Handler tests for plan lifecycle and the submit-time check.
- One database case covering row-level security on the new tables.

## Acceptance criteria

- Existing crop planning tests pass unchanged.
- OpenAPI baseline diff contains only new routes.
- Gap audit "Advanced crop planning" row and `status.json` D008 updated.
