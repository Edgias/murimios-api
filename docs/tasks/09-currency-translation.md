# 09. Currency translation in consolidation

Size: M. Migration: yes. Depends on: 01.

## Goal

An enterprise consolidation run in one presentation currency includes
transactions recorded in other currencies, translated at a recorded rate,
instead of silently leaving them out.

## Context

- `src/Application/Common/Finance/EnterpriseConsolidationEngine.cs` selects
  transactions with `x.Currency == currency`. Anything else is ignored with no
  warning in the result.
- Entry points: `src/Application/EnterpriseConsolidation/CreateConsolidation`
  and `GetConsolidation`; aggregate `src/Domain/EnterpriseConsolidationRun`.
- `README.md` states that money is never silently converted. Keep that promise:
  translation must be explicit, sourced and auditable.
- There is a legacy `Currency` slice (`src/Application/Currency`) on the disabled
  legacy context. Do not build on it.

## Requirements

1. A tenant-owned exchange-rate record: base currency, quote currency, rate,
   effective date, source label, who recorded it. Append-only; a correction is a
   new record that supersedes the old one, consistent with the existing
   correction pattern.
2. Use cases to record a rate and list rates, under the Finance feature, with
   the same authorisation as other finance mutations.
3. Consolidation translates each foreign-currency amount using the latest rate
   effective on or before the transaction date. The run stores, per line or per
   currency, the original amount, the rate used and its record id.
4. If a required rate is missing the run fails with a clear, machine-readable
   error naming the currency pair and date. It never falls back to 1.0 and never
   drops the transaction.
5. Intercompany elimination rules keep working when the two sides are in
   different currencies; any translation difference is reported as its own line
   rather than hidden.
6. Rounding follows the existing money primitive rules in `src/Domain/Common`.

## Tests

- Engine tests in `tests/Infrastructure.IntegrationTests/FinanceTests.cs` style:
  single currency unchanged; two currencies translated; missing rate fails;
  rate selection by effective date; elimination across currencies.
- Extend `EnterpriseConsolidationIntegrationTests.cs` with one database case and
  confirm row-level security on the new table.

## Scope limits

- No external rate provider. Rates are entered through the API.
- Farm and enterprise profitability reports are out of scope.

## Acceptance criteria

- Existing single-currency consolidation results are byte-for-byte unchanged.
- New routes appear in the reviewed OpenAPI baseline diff and nothing else does.
- Gap audit "Finance" row and `status.json` D009 updated.
