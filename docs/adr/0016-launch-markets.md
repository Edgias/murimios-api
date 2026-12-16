# 0016. Launch markets: the USA, the EU and seven African countries

- Status: Accepted (owner decision, 14 December 2026)
- Date: 2026-12-14
- Related tasks: [23](../tasks/23-us-fsma-204-pack.md) (US traceability),
  [26](../tasks/26-africa-market-requirements.md) (verified African
  requirements), [27](../tasks/27-africa-market-profiles.md) (market profiles),
  [28](../tasks/28-country-payment-routing.md) (per-country payments).

## Context

Market choice drives regulation, payments, currencies, units, languages,
machinery vendors and where data is stored. The original plans left geography
open (status D030).

## Decision

MurimiOS launches in:

- **The United States.**
- **The European Union.**
- **Africa**, first in **Zimbabwe, South Africa, Botswana, Zambia, Tanzania,
  Uganda and Kenya**.

What follows from that, each recorded in its own ADR or task:

- Regional defaults per tenant (country, currency, locale, time zone, crop-year
  start, units) come from market profiles (task 27), built on the existing
  regional settings.
- Compliance content per market: EUDR and EU pesticide data already exist; US
  FSMA 204 traceability is task 23; African requirements are researched with
  sources first (task 26), before any implementation brief.
- Payments: Stripe for the USA and the EU; per-country providers for Africa,
  interface only for now ([0013](0013-payments-provider-port-stripe-first.md)).
- Machinery vendors: the most used in the USA and the EU
  ([0014](0014-accounting-and-machinery-integrations.md)).
- Hosting in one EU region ([0015](0015-hosting-single-digitalocean-droplet.md)).

## Consequences

- Multi-currency is required from launch: consolidation must translate
  currencies (task 09) and every amount must carry its currency.
- Metric and US customary units both matter; the unit conversion catalogue is
  used, not optional.
- African markets depend on mobile money and on payment providers we have not
  chosen, so self-service paid sign-up there waits for those adapters.
- Data residency for US and African customers is an open question
  (see `docs/tasks/README.md`, "Still open").
- Livestock identification, movement and veterinary rules differ by country;
  the existing livestock adapters cover only some European schemes.

## Evidence in code

- `src/Domain/TenantRegionalSettings/TenantRegionalSettings.cs` - country, currency, locale, time zone, crop-year start and units per tenant.
- `src/Domain/MarketProfile/MarketProfile.cs` - market-profile catalogue for every launch country (task 27); `src/Domain/Common/Iso4217.cs` - ISO 4217 minor units.
- `src/Application/RegionalFoundation/` - settings, reference catalogues and quantity conversion.
- `src/Domain/TenantPlacement/TenantPlacement.cs` - region and residency country.
- `src/Application/Eudr/` and `src/Infrastructure/Integrations/EuPesticidesRegulatoryAdapter.cs` - EU compliance already built.
- `src/Infrastructure/Integrations/Livestock/ScotEidMovementAdapter.cs`, `src/Infrastructure/Integrations/Livestock/IcarAdeExchangeAdapter.cs` - existing livestock exchange adapters.
- `src/Domain/Currency/Currency.cs`, `src/Application/EnterpriseConsolidation/` - currency handling that task 09 extends.
- `docs/tasks/README.md` - "Owner decisions recorded 14 December 2026".
