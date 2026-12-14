# 0001. Module shape: clean architecture, vertical slices and Dispatcher

- Status: Accepted for the `EdgIQ.MurimiOS` namespace prefix and the Dispatcher
  use-case pipeline. Proposed (as built) for the rest of the module shape.
- Date: 2026-12-14
- Related tasks: [05](../tasks/05-delete-legacy-endpoints.md) removes the last
  MediatR use and the legacy data context.

## Context

The engineering plan asked for a modular monolith with `BuildingBlocks/` and one
`Modules/{Module}/` folder per bounded context, each owning a PostgreSQL schema,
and an ADR on schema-per-module versus separate databases. The refactor brief in
`docs/requirements/refactor-to-clean-vertical-slices.md` later moved the code to
clean architecture with vertical slices. That refactor is what exists now.

## Decision

- One solution, five production projects: `Domain`, `Application`,
  `Infrastructure`, `API` and `Worker`. All namespaces start `EdgIQ.MurimiOS`.
- Dependencies point inwards. Domain depends on no other project. Application
  references Domain only and has no ASP.NET types. Infrastructure implements
  Application ports. API and Worker are composition roots.
- Domain is grouped by aggregate (`src/Domain/{Aggregate}/`).
- Each use case is a vertical slice: a command or query plus handler in
  `src/Application/{Feature}/{UseCase}/`, and a thin endpoint in
  `src/API/Endpoints/{Feature}/{UseCase}/` that binds the request, sends it
  through `EdgIQ.Dispatcher.ISender`, and maps the `UseCaseResult` to HTTP.
  Slices do not depend on each other; shared code lives in `Application/Common`.
- One PostgreSQL database and one EF Core context (`PlatformDbContext`) hold all
  modules. Modules are separated by PostgreSQL schema (about thirty schemas,
  such as `farm`, `livestock`, `finance`, `traceability`, `analytics`), not by
  separate databases or contexts.
- Two documented exceptions remain in Domain: a NetTopologySuite reference for
  geometry types (see [0004](0004-geometry-and-boundary-versioning.md)) and a
  MediatR reference used only by legacy domain events. The MediatR exception
  goes away with task 05 ([0011](0011-delete-legacy-endpoints.md)).

## Consequences

- Architecture tests enforce layering and the no-cross-slice rule, so drift
  fails the build rather than a review.
- One context and one database keep transactions, row-level security and
  migrations simple. The cost is one large model snapshot: migration tasks
  cannot merge in parallel (rule 5 in `docs/tasks/README.md`).
- Schema-per-module gives a later split a clear seam, but cross-schema foreign
  keys exist and would have to be cut first. Splitting into separate services or
  databases per module is not planned.
- Many handler and domain files carry whole methods on single long lines from
  the automated refactor. This is a readability cost, not a design choice.

## Evidence in code

- `tests/ArchitectureTests/ArchitectureRulesTests.cs` - layering rules and
  `Application_use_cases_have_no_cross_slice_dependencies`.
- `src/Infrastructure/DependencyInjection/ApplicationServiceCollectionExtensions.cs` -
  `AddDispatcher` registers every handler from the Application assembly.
- `src/Application/Application.csproj` - `EdgIQ.Dispatcher` 1.0.2.
- `src/API/Endpoints/Farms/GetFarms/GetFarmsEndpoint.cs` - a typical thin endpoint.
- `src/API/Infrastructure/UseCaseResultAdapter.cs` - maps use-case results to HTTP.
- `src/Infrastructure/Data/PlatformDbContext.cs` - the single context.
- `src/Infrastructure/Data/Config/` - per-aggregate configuration with
  `ToTable(name, schema)`.
- `src/Domain/Domain.csproj` - the MediatR and NetTopologySuite exceptions.
- `src/Application/Common/Abstractions/ILegacyDbContext.cs` and
  `src/Infrastructure/Data/MurimiOSDbContext.cs` - the legacy context that task 05 removes.
- `docs/clean-vertical-slices-report.md` - history of the refactor.
