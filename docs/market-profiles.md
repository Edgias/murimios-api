# Market profiles and currency minor units (task 27)

Creating a tenant for a launch market (ADR 0016) can apply that country's
regional defaults in one step, and money is rounded with each currency's ISO
4217 minor units.

## Catalogue

`src/Domain/MarketProfile/MarketProfile.cs`, version `2026.12.1`
(`MarketProfiles.CatalogueVersion`). Change the version whenever an entry
changes; each tenant records the version it was provisioned with
(`tenant_regional_settings.market_profile_version`).

| Group | Countries | Currency | Units | Crop year starts |
| --- | --- | --- | --- | --- |
| United States | US (`America/Chicago`, `en-US`) | USD | acre, lb, US gal, °F | January |
| European Union | all 27 member states, each with its own capital time zone and national locale | EUR; CZK, DKK, HUF, PLN, RON, SEK where the euro is not used | ha, kg, L, °C | January |
| East Africa | KE, TZ, UG | KES, TZS, UGX | ha, kg, L, °C | January |
| Southern Africa | ZW, ZA, BW, ZM | USD with ZWG as a secondary currency (ZW); ZAR, BWP, ZMW | ha, kg, L, °C | August |

- Bulgaria uses the euro: the ISO list withdrew BGN in January 2026.
- African locales are English (`en-KE`, `en-ZW`, ...): task 26 found no
  required language other than English for launch, so English is the only
  shipped language.
- The United States spans several time zones. Central is the default;
  provisioning can pass another.
- Crop-year start months are conventions, not sourced rules: the calendar year
  in the northern hemisphere and East Africa (two rainy seasons), August in
  southern Africa so one summer season (planted October to December, harvested
  April to June) falls in one crop year. This matches the existing seed data.
- `GET /api/v1/reference-data/market-profiles?locale=` lists the catalogue
  with country and region names looked up by locale.

## ISO 4217

`src/Domain/Common/Iso4217.cs` holds every active ISO 4217 List One entry with
numeric minor units (165 codes). Source: the SIX maintenance-agency list as
mirrored by `datasets/currency-codes` (`data/codes-all.csv`), read 16 December
2026. The SIX host itself is not reachable from the build environment; the
mirror already shows the 2026 BGN withdrawal and ZWG (minor units 2).

Launch currencies: USD, EUR, CZK, DKK, HUF, PLN, RON, SEK, ZAR, BWP, ZMW, ZWG,
TZS and KES have 2 minor units; **UGX has 0**. Task 26 noted several shillings
are used without decimals in practice; only UGX is zero-decimal in ISO, and the
catalogue follows ISO.

Money columns are `numeric(…, 2)`. `Iso4217.Round` rounds half away from zero
to `min(minor units, 2)`: zero-decimal currencies round to whole units, and the
few three- and four-decimal currencies (BHD, KWD, …, none in a launch market)
stay at two decimals until those columns are widened. An unknown three-letter
code keeps the previous two-decimal behaviour. `Money.Format` shows the full
ISO minor units.

## Rounding sites changed

Every place that rounded money to two decimals now uses the currency:

| Site | What is rounded |
| --- | --- |
| `Domain/FinanceTransaction/FinanceTransaction.cs` | transaction amount |
| `Domain/FinanceTransaction/CostAllocation.cs` | allocation amount (new optional `currency` argument; every caller passes it) |
| `Domain/FinanceOpeningBalance/FinanceOpeningBalance.cs` | opening balance |
| `Domain/LabourCostEntry/LabourCostEntry.cs` | total cost |
| `Domain/MachineryCostEntry/MachineryCostEntry.cs` | additional cost, total cost |
| `Domain/CropPlan/CropPlanResourceBudget.cs` | planned cost |
| `Domain/CropPlan/CropPlanAllocation.cs` | planned revenue |
| `Domain/SupplyContract/ContractReconciliation.cs` | gross and payable checks |
| `Domain/IntercompanyEliminationRule/IntercompanyEliminationRule.cs` | balancing tolerance |
| `Domain/AccountingImportBatch/AccountingStatementLine.cs` | statement amount |
| `Domain/AccountingReconciliation/AccountingReconciliation.cs` | difference and tolerance (new optional `currency`; the reconcile handler passes the line currency) |
| `Domain/Common/Money.cs` | `Format` (was always `N2`), new `Round()` |
| `Application/Finance/CreateTransaction/CreateTransactionHandler.cs` | allocations-equal-amount check |
| `Application/Finance/RecordLabour/RecordLabourHandler.cs` | total before posting |
| `Application/Finance/RecordMachinery/RecordMachineryHandler.cs` | total before posting |
| `Application/SupplierCompletion/Reconcile/ReconcileHandler.cs` | gross and payable |
| `Application/Common/SupplyNetwork/ContractPricing.cs` | quoted gross amount |
| `Application/Common/Finance/CurrencyTranslator.cs` | translated amount, in the presentation currency |
| Database checks `ck_finance_consolidation_translation`, `ck_contract_reconciliation_amounts` | now round with `finance.currency_stored_decimals(currency)` (migration `AddMarketProfiles`) |

Not money, left unchanged: percentages (profitability match rate, compliance
and supplier risk scores, allocation percentage), durations, analytics values,
exchange-rate scale, ISOXML quantities and request timings in `Program.cs`.

## Secondary currencies

`TenantRegionalSettings.SecondaryCurrencies` lists further currencies a tenant
records in day to day; the Zimbabwe profile sets ZWG. They are set by the
profile at provisioning or with `secondaryCurrencies` on
`PUT /api/v1/settings/regional` (left out keeps them; an empty list clears).
Each must be an active ISO code. Transactions keep their own currency, farm
and enterprise profitability reports are per currency (`currency` parameter)
and state it, and translation happens only in a consolidation run with a
presentation currency (task 09). Secondary currencies are informational: a
transaction in any currency is still accepted, as before.

## Provisioning

`POST /api/v1/saas/account` takes `applyMarketProfile`. When true, the country
must have a profile (`market_profile_unknown` otherwise); billing currency and
time zone may be left out and default to the profile's; the tenant's regional
settings are created (or replaced) from the profile, using the request's time
zone when one is given. Without the flag, provisioning is unchanged and creates
no regional settings. Existing tenants are not migrated.

## Localization

`Application/Common/Localization`: `LocaleFallback.Chain` (requested culture,
its parents, then English) is shared by notification templates and by
`ServerText`, which reads embedded JSON per culture
(`ServerText/{culture}.json`). Only `en.json` ships. Tenant e-mails
(notifications, supplier invitations, supplier self-service) now pass the
tenant's regional-settings locale; account e-mails stay English.

## Seed data

`tools/SeedData` adds four market-sample tenants with their profile applied:
US, DE (European Union), KE (East Africa) and ZW (Southern Africa).
