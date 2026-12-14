# 0011. Legacy endpoints are deleted

- Status: Accepted, implementation pending (owner decision, 14 December 2026).
  Deletion is [task 05](../tasks/05-delete-legacy-endpoints.md).
- Date: 2026-12-14

## Context

Before the platform rewrite, MurimiOS had an older CRUD API over a separate EF
Core context (`MurimiOSDbContext`) using MediatR. After the refactor those
routes were kept behind a feature flag, `Features:LegacyEndpointsEnabled`,
which is `false` by default. They were never fully wired: the production host
never registers MediatR for the legacy context, and `EquipmentEndpoints` and
`EquipmentCategoryEndpoints` both declare `MapMachineryCategories`, hiding
routes. They are not in the published OpenAPI baseline. During the .NET 11
upgrade, turning the flag on broke Swagger generation.

## Decision

Delete the legacy API surface and everything that exists only to support it:
the endpoint folders mapped by `RegisterEndpoints`, the Application slices that
depend on `ILegacyDbContext`, `MurimiOSDbContext` and its configurations, the
feature flag, and the MediatR package references. Platform endpoints are the
only API.

## Consequences

- One data context and one dispatch mechanism (Dispatcher, see
  [0001](0001-clean-architecture-vertical-slices.md)). The MediatR exception in
  `Domain` goes away.
- `SingleResponsePerStatusCodeProvider`, added to work around the Swagger
  failure, may become unnecessary (task 16 checks).
- Anyone still calling a legacy route loses it. None is in the published
  contract, and the routes are off by default, so no supported client should.
- The published OpenAPI baseline does not change.

## Evidence in code

These are the pieces that exist today and that task 05 removes:

- `src/API/Program.cs` - the `Features:LegacyEndpointsEnabled` flag, the conditional `AddDbContext<MurimiOSDbContext>` and `app.RegisterEndpoints()`.
- `src/API/appsettings.json` - `"LegacyEndpointsEnabled": false`.
- `src/API/Infrastructure/Extensions/EndpointsRegistrationExtensions.cs`
- `src/API/Endpoints/Equipment/EquipmentEndpoints.cs` and `src/API/Endpoints/EquipmentCategory/` - the duplicated `MapMachineryCategories`.
- `src/Infrastructure/Data/MurimiOSDbContext.cs`
- `src/Application/Common/Abstractions/ILegacyDbContext.cs`
- `src/Infrastructure/DependencyInjection/ApplicationServiceCollectionExtensions.cs` - the `ILegacyDbContext` registration.
- `src/Domain/Domain.csproj` - the MediatR package reference; `src/Domain/Common/BaseDomainEvent.cs` uses it.
- `src/API/Infrastructure/Filters/SingleResponsePerStatusCodeProvider.cs`
