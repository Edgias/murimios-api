# 05. Delete legacy endpoints

Size: M. Migration: no. Depends on: none.

Owner decision, 14 December 2026: delete the legacy endpoints.

## Goal

Remove the disabled legacy API surface and everything that exists only to
support it, including the MediatR dependency, so the codebase has one data
context and one dispatch mechanism.

## Context

- The legacy routes are mapped only when `Features:LegacyEndpointsEnabled=true`
  (`src/API/Program.cs`, `src/API/Infrastructure/Extensions/
  EndpointsRegistrationExtensions.cs`). They are off by default, were never
  fully wired (missing MediatR registration, a naming collision that hides five
  equipment routes) and are not in the published contract baseline.
- Legacy pieces, to be confirmed by search before deleting:
  - API endpoint folders registered by `RegisterEndpoints` plus
    `src/API/Endpoints/Equipment`, and the `WithParameterValidation` filter if
    nothing else uses it.
  - Application slices that depend on `ILegacyDbContext` (Asset, Bins, BinType,
    Crop, CropCategory, CropProduction, CropUnit, CropVariety, Currency,
    Customer, Equipment, EquipmentCategory, Field, FieldMeasurement,
    ItemCategory, Loan, Location, NumberSequence, OwnershipType, Season,
    SeasonStatus, SoilType, WorkItem and its category, status and sub-category
    slices, YieldMeasurement).
  - `src/Infrastructure/Data/MurimiOSDbContext.cs`, its entity configurations,
    `src/Infrastructure/BusinessServices`, and the legacy registrations in
    `src/Infrastructure/DependencyInjection`.
  - `ILegacyDbContext`, and the quotation, sales order and sales invoice ports
    in `src/Application/Common/Abstractions` if only legacy code uses them.
  - Domain aggregates used only by the legacy context.
  - `MediatR` in `src/Domain/Domain.csproj` and `BaseDomainEvent`.
  - `tests/API.FunctionalTests/LegacyContractTests.cs` and the MediatR assertion
    in `tests/Application.UnitTests/DomainBoundaryTests.cs`.

## Method

1. Build the dependency picture first. For every type you plan to delete, prove
   by search that nothing on the platform path (`PlatformDbContext`,
   `/api/v1` endpoints, Worker, SeedData) references it. Some names collide
   with platform concepts (crop, field, season, equipment); go by namespace and
   usage, not by name.
2. Delete from the outside in: endpoints, then Application slices, then
   Infrastructure, then Domain, building after each layer.
3. `BaseDomainEvent` currently implements MediatR's `INotification`. If platform
   aggregates raise domain events through it, keep the type and drop only the
   MediatR interface; if nothing consumes them, say so in the PR.
4. Remove the `Features:LegacyEndpointsEnabled` setting from configuration
   files and documentation.
5. Remove `SingleResponsePerStatusCodeProvider` and its registration if no
   remaining endpoint declares two responses for one status code; verify by
   generating the Swagger document.

## Scope limits

- `PlatformDbContext` and its migrations do not change. If deleting a type would
  alter the platform model (check with
  `dotnet ef migrations has-pending-model-changes`), stop: that type is not
  legacy.
- Do not drop database tables. The legacy context had no migrations in this
  repository.
- Leave `tools/Refactoring` alone except for what is needed to keep the
  solution building; it is a historical one-shot tool. If it cannot build
  without legacy types, remove it from the solution and say so.

## Acceptance criteria

- No reference to `MediatR`, `ILegacyDbContext`, `MurimiOSDbContext` or
  `LegacyEndpointsEnabled` remains in `src/` or `tests/`.
- Build and default tests pass; architecture tests pass.
- `OpenApi_contract_remains_unchanged` passes with the baseline untouched.
- `AGENTS.md` (the "legacy MediatR and geometry exceptions" line), the gap audit
  "Known unchanged backend issues", the handoff and `status.json` D032 are
  updated to say the legacy surface is gone.
