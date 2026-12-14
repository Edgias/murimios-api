# 26. Africa launch markets: verified requirements

Size: M. Migration: no. Depends on: none. Research and documentation only.

Owner decision, 14 December 2026: the first African markets are Zimbabwe,
South Africa, Botswana, Zambia, Tanzania, Uganda and Kenya.

## Goal

One sourced requirements file per country, so that later implementation briefs
for these markets rest on checked facts instead of assumptions. Nobody has yet
verified what each country requires of a farm, livestock and traceability
platform.

## Why this is a research task first

The planner checked a few facts by web search on 14 December 2026 and found the
public picture uneven:

- Botswana runs a mandatory national cattle system, BAITS (Botswana Animal
  Identification and Traceability System), covering registration, ownership
  transfer, arrivals, veterinary treatments and removals, with RFID ear tags.
  This is confirmed from Botswana government pages.
- Southern African beef exporters built traceability mainly to reach the EU
  market; East African schemes were largely pilots at the time of the sources
  found. Current national systems in the other six countries were not
  confirmed.
- Payment coverage by provider could not be confirmed per country (task 28).

Treat everything not listed above as unknown.

## Deliverable

`docs/markets/africa/<country>.md` for each of the seven countries, plus
`docs/markets/africa/README.md` summarising and ranking the follow-up work.
Each country file covers, with a source link and access date for every claim:

1. Livestock: the national identification and traceability system if one
   exists, who must use it, species covered, the events that must be reported,
   deadlines, identifier formats, and whether any electronic submission
   interface or file format is published. Movement permits and veterinary
   certificates required for moving animals.
2. Veterinary medicines: withdrawal-period rules and the regulator's product
   register, and whether it is published as data.
3. Crop protection: the pesticide registration authority and whether its
   register of approved products is available as data.
4. Farm assurance and export schemes actually used: for example localg.a.p.
   and GLOBALG.A.P., national horticulture standards, export inspection bodies
   and their record requirements.
5. Land: common tenure types and identifiers, so the digital-twin tenure
   records can represent them.
6. Data protection: the governing law, the regulator, registration duties for
   a data controller, and any rule about storing or transferring personal data
   outside the country. This feeds the hosting-region decision in task 22.
7. Money: currency or currencies in everyday farm use, decimal conventions,
   and any tax invoice requirements that affect billing customers there.
8. Languages commonly needed in the field.
9. Connectivity notes relevant to offline use, where a reliable source exists.

For each item, state how MurimiOS covers it today, citing code paths, and what
is missing.

## Rules

- Primary sources first: regulators, ministries, standards bodies. Mark any
  claim that rests only on a secondary source.
- Where nothing reliable is found, write "not found" and what was searched.
  Do not fill gaps with plausible guesses.
- No code changes.

## Acceptance criteria

- Seven country files and a summary exist, every factual claim carries a
  source.
- The summary proposes follow-up implementation briefs in priority order (for
  example a BAITS-ready livestock export, a regional standard pack), each with
  a one-paragraph scope, and lists the questions only the owner can answer.
- `docs/tasks/README.md` "Still open" is updated to point at the summary.
