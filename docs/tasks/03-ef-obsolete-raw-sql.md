# 03. Replace obsolete EF raw-SQL calls

Size: S. Migration: no. Depends on: 01 (so behaviour can be checked on a database).

## Goal

Remove the 18 `CS0618` warnings so the build is warning-free and the code does
not break when EF Core removes the obsolete methods.

## Context

EF Core 11 marks `FromSqlInterpolated` and `ExecuteSqlInterpolatedAsync` obsolete
in favour of `FromSql` and `ExecuteSqlAsync`. Both replacements take the same
`FormattableString` and parameterise it the same way. The call sites are:

- `src/Infrastructure/Identity/OrganisationScopeAccess.cs`
- `src/Application/Traceability/CreateTransformation`, `CreateDelivery`
- `src/Application/Sync/PostSyncPush/SyncCommandProcessor.cs` (two calls)
- `src/Application/SupplyNetwork/ReadSharedTrace`, `ReadSharedHarvestLots`
- `src/Application/PublicEnterprise/ResolveTransparency`, `IssueTransparencyToken`
- `src/Application/ProviderIntegration/RotateCredential`
- `src/Application/LivestockStatutory/SubmitDocument`, `CreateCropFeedTransfer`
- `src/Application/LivestockRecords/CreateFeedAllocation`
- `src/Application/LivestockExchange/Submit`, `Acknowledge`
- `src/Application/Finance/GetEnterpriseProfitability`
- `src/Application/Analytics/OrganisationDashboard`, `Benchmark`

Run the build to get the authoritative list.

## Scope limits

- Mechanical replacement only. Do not change the SQL text, do not switch any call
  to `FromSqlRaw` or string concatenation, and do not reformat the surrounding
  lines.
- Several of these calls go through security-definer functions that enforce
  cross-tenant grants. Their behaviour must be identical.

## Acceptance criteria

- `dotnet build MurimiOS.sln` reports 0 warnings.
- Default tests pass, and the opt-in database tests pass against a fresh
  database with the same counts task 01 recorded.
- OpenAPI baseline untouched.
