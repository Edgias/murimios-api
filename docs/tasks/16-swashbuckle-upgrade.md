# 16. Swashbuckle upgrade

Size: S. Migration: no. Depends on: 02 (CI catches contract drift), 05.

## Goal

Move off Swashbuckle.AspNetCore 6.7.3, which predates .NET 9, and remove the
workaround added during the .NET 11 upgrade, without changing the published API
contract.

## Context

- `src/API/API.csproj` references Swashbuckle.AspNetCore 6.7.3. Version 11.x is
  current.
- `src/API/Infrastructure/Filters/SingleResponsePerStatusCodeProvider.cs`
  exists only because 6.7.3 throws on two response descriptions with the same
  status code. It is registered in `src/API/Program.cs`.
- Schema ids come from `src/API/Infrastructure/PublishedSchemaIds.cs`.
- The contract test compares the generated document to
  `tests/API.FunctionalTests/Contracts/platform-openapi.json` after key
  ordering. Newer Swashbuckle versions use a newer Microsoft.OpenApi and may
  emit a different OpenAPI version or different nullable and enum shapes.

## Steps

1. Upgrade the package and fix compile errors.
2. Configure the generator so the emitted document is as close as possible to
   the current baseline (document version, nullable handling, schema ids).
3. Diff the generated document against the baseline. Classify every difference
   as either representational (same contract, different encoding) or a real
   contract change.
4. If only representational differences remain, update the baseline in the same
   PR and list the classes of difference in the PR description. If any real
   contract change appears, stop and report instead of updating the baseline.
5. Remove `SingleResponsePerStatusCodeProvider` and its registration if the new
   version handles duplicate status codes; otherwise keep it and say why.

## Scope limits

- Do not switch to a different OpenAPI generator.
- Do not change endpoint metadata to make the diff smaller.

## Acceptance criteria

- `OpenApi_contract_remains_unchanged` passes (and `LegacyContractTests`, if task
  05 has not removed it yet).
- The PR description contains the classified diff summary.
- The frontend repository (`Edgias/murimios-app`) is not affected; note in the
  PR whether it consumes the Swagger document.
