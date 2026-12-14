# 27. Market profiles for the launch countries

Size: M. Migration: maybe. Depends on: 09 (exchange rates). Benefits from 26.

## Goal

Creating a tenant for any launch market (the USA, an EU country, Zimbabwe,
South Africa, Botswana, Zambia, Tanzania, Uganda or Kenya) gives it correct
regional defaults in one step, and money is handled correctly in each
market's currency.

## Context

- `src/Domain/TenantRegionalSettings` holds time zone, currency, locale and
  unit preferences per tenant; `src/Application/RegionalFoundation` exposes
  settings, units and reference catalogues.
- `CurrencyCode` (`src/Domain/Common/Money.cs`) accepts any three letters, so
  no currency is blocked, but nothing knows how many decimal places a currency
  uses. Several launch currencies are effectively whole-unit in practice.
- `tools/SeedData` seeds two tenants on `Africa/Harare`.
- Zimbabwe uses more than one currency day to day (the local currency and the
  US dollar). Tenants there need to record and report in both; task 09 provides
  the exchange-rate records.
- Billing (task 18) prices plans per currency.

## Requirements

1. A versioned market-profile catalogue as reference data: country code,
   default time zone, default currency and other accepted currencies, default
   locale, measurement defaults, and currency minor-unit rules. Cover the USA,
   the EU member states as a group with per-country time zone and currency
   where they differ, and the seven African countries. Take currency codes and
   minor units from the current ISO 4217 list, not from memory.
2. Tenant provisioning (`src/Application/SaasControlPlane/ProvisionAccount`)
   accepts a country and applies its profile to regional settings. Existing
   tenants are unchanged.
3. Money rounding and display use the currency's minor units everywhere money
   is rounded today. Find the rounding sites first and list them in the PR.
4. A tenant can enable secondary currencies. Transactions keep their original
   currency; reports state their currency and use task 09's translation only
   when asked.
5. Notification templates (task 14) and any user-facing server text can be
   looked up by locale, with English as the fallback. Add the mechanism and
   keep English as the only shipped language unless task 26 has identified
   required languages.
6. SeedData gains one sample tenant per region group (USA, EU, East Africa,
   Southern Africa) so each profile is exercised.

## Tests

- Profile application at provisioning for each launch country.
- Rounding tests for a two-decimal and a zero-decimal currency.
- Dual-currency tenant: transactions in both, each report correct in its own.

## Scope limits

- No tax calculation and no country-specific compliance rules (those follow
  task 26).
- No translation work.

## Acceptance criteria

- Existing tenants and tests behave identically.
- OpenAPI baseline diff limited to the provisioning request and profile list.
- Gap audit "Farm digital twin" launch-taxonomy note and `status.json` D030
  updated.
