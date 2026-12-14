# 05. Legacy endpoint composition

Size: S. Migration: no. Depends on: none.

## Goal

When `Features:LegacyEndpointsEnabled=true`, the host starts with every legacy
route registered and able to resolve its dependencies. The default (flag off)
behaviour and the published contract do not change.

## Context

- `src/API/Infrastructure/Extensions/EndpointsRegistrationExtensions.cs` calls
  `MapMachineryCategories()` once. Both
  `src/API/Endpoints/Equipment/EquipmentEndpoints.cs` and
  `src/API/Endpoints/EquipmentCategory/EquipmentCategoryEndpoints.cs` declare a
  method with that name, so the five equipment routes are never mapped.
- `MurimiOSDbContext` (`src/Infrastructure/Data/MurimiOSDbContext.cs`) depends on
  MediatR's `IMediator`. `src/API/Program.cs` registers the context when the flag
  is on but never registers MediatR. `LegacyContractTests` works around this by
  injecting a mediator in the test.
- The owner has not decided whether legacy endpoints stay long term. This task
  makes them correct behind the flag. If you find they cannot work without
  larger changes, stop and report.

## Changes

1. Rename the equipment mapper to `MapEquipment` and call it from
   `RegisterEndpoints`.
2. Register `IMediator` for the legacy context inside the existing
   `if (legacyEndpointsEnabled)` block in `Program.cs`.
3. Remove the test-only mediator registration from `LegacyContractTests` and
   extend the test to assert that an equipment route and an equipment-category
   route are both present in the Swagger document.

## Scope limits

- Keep MediatR confined to the legacy path. Do not introduce it anywhere else.
- Do not turn the flag on by default.

## Acceptance criteria

- `LegacyContractTests` passes without supplying its own mediator.
- `OpenApi_contract_remains_unchanged` passes with the baseline file untouched.
- Gap audit "Known unchanged backend issues" and `status.json` D032 updated.
