# Africa launch markets: requirements summary

Task 26 deliverable. Research only, no code changes. Researched 14 December 2026
by web search and by reading the pages cited; no regulator was contacted and no
legal opinion was taken. Treat every finding as a starting point for a lawyer or
regulator in that country, not as advice.

| Country | File |
| --- | --- |
| Zimbabwe | [zimbabwe.md](zimbabwe.md) |
| South Africa | [south-africa.md](south-africa.md) |
| Botswana | [botswana.md](botswana.md) |
| Zambia | [zambia.md](zambia.md) |
| Tanzania | [tanzania.md](tanzania.md) |
| Uganda | [uganda.md](uganda.md) |
| Kenya | [kenya.md](kenya.md) |

## How the evidence is marked

- **P** primary: a government, regulator or ministry page, or the text of a law
  as published by a legal information institute (ZambiaLII, ULII, TanzLII,
  ZimLII, Kenya Law) or FAOLEX.
- **S** secondary: law firms, news, vendors, NGOs, Wikipedia. Claims resting
  only on S sources are marked in the text.
- **Search result only**: the link was found by search but the page was not
  opened, or could not be. The claim then rests on the title alone and must be
  checked before it is relied on.
- **Not found**: searched, nothing reliable. Each case says what was searched.

Several official sites refused automated access (MCAZ online register, NDA
Uganda PDFs, Kenya Law's Land Registration Act page, ZambiaLII's HTML view,
Uganda Radio Network). A person with a browser can probably open them.

## The picture in one table

| | Livestock ID law | National livestock system and interface | Vet medicine register published | Pesticide register published | Data protection: registration | Data protection: storage | E-invoicing |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Zimbabwe | Brands Act; cattle branding regulations (2003, text not found) | DVS stock-card system announced 2025; no interface found | MCAZ online register (not opened) | DR&SS PDF of active ingredients | POTRAZ licence, yearly | Adequacy or consent | ZIMRA FDMS, API published |
| South Africa | Marks under Act 6 of 2002; **draft** INTERGIS tag regulations (Oct 2026) | INTERGIS planned; no interface stated | SAHPRA PDF list, no withdrawal periods | Not found | Information officer | Adequacy, consent or contract | Not before 2030 |
| Botswana | BAITS, mandatory for cattle | BAITS web portal; **no API found** | Stated as published; not found | Not found | No general duty in Bill read | Adequacy decision plus ministerial order | E-billing from 1 April 2027 (S) |
| Zambia | Act 2 of 2024, all animals; marking rules by gazette notice (not found) | Database required by law; no interface found | Not found | Not found | Mandatory registration | **Must be stored in Zambia (s.70)** | ZRA Smart Invoice, REST API (S) |
| Tanzania | Act 12 of 2010 (Mainland) | Registry may be web-based; current form not found | Not found | Kept, not required to be published | Mandatory, 5 years | Application per transfer | TRA EFD/VFD |
| Uganda | **None** found | U-LITS (status unclear, S) | NDA PDF editions to July 2024 | **MAAIF PDF, about 700 products with registration numbers** | NITA-U register | Adequacy or consent | URA EFRIS, API |
| Kenya | **Bill** 2026 (validated July 2026) | Planned central database | VMD category lists | PCPB site (not opened) | ODPC, 2 years, foreign entities included | Not read | KRA eTIMS, OSCU/VSCU |

## Findings that change plans

1. **Zambia requires personal data to be processed and stored in Zambia**
   (Data Protection Act 2021, s.70), unless the Minister has prescribed
   categories that may go abroad. Task 22's single EU droplet cannot serve Zambian
   tenants as the law reads, unless such a prescription exists.
2. **Electronic tax invoicing is already mandatory in five of the seven
   countries** (Kenya, Uganda, Zambia, Zimbabwe, Tanzania) and starts in
   Botswana in April 2027. In Kenya and Zambia a buyer cannot claim input VAT or
   deduct the expense without the government-cleared invoice. MurimiOS's own
   subscription invoices to customers there are affected, as are any sales
   invoices farms raise in MurimiOS.
3. **Only Botswana has a working national cattle traceability system** with
   online farmer services. No country publishes a machine interface for
   livestock reporting. South Africa and Kenya have draft rules in 2026; Uganda
   has none.
4. **Botswana's beef exports to the EU are suspended** since April 2026 after
   foot-and-mouth disease (S). The original reason to build BAITS integration
   first, EU export compliance, is on hold.
5. **MurimiOS itself must register or be licensed** as a data controller or
   processor in Kenya, Uganda, Tanzania, Zambia and Zimbabwe before taking
   customers there, and Zimbabwe's licence is renewed every year.

## What MurimiOS has today

Checked on `main` at `88e95e7`. These apply to every country; country files add
specifics.

| Area | Exists | Missing for these markets |
| --- | --- | --- |
| Livestock identity | `LivestockSubject`, `LivestockIdentifier` (free-text namespace and value), `LivestockHolding` (code, type) in `src/Domain/` | Tag pairs (electronic plus visual), tag colour, ear position, keeper or owner registration number, brand certificate |
| Livestock events | Movement types Birth, Purchase, Transfer, Sale, Death (`src/Domain/LivestockSubject/LivestockMovementType.cs`); health events; reproduction events | Arrival, tag loss, tag replacement, theft or loss, quarantine holding type |
| Regulatory reporting | Versioned `LivestockRegulatoryProfile` with deadlines and source URI; statutory movement documents with submission attempts (`src/Domain/LivestockStatutoryMovementDocument/`) | Built-in profiles only for Scotland and ICAR (`src/Application/Common/Livestock/LivestockRegulatoryDefaults.cs`); exchange types only Movement, BreedRegistration, MilkRecording |
| Veterinary medicines | `VeterinaryMedicine` with meat and milk withdrawal; treatments compute hold-until dates; dispatch eligibility | Registration number, regulator, national register import |
| Crop protection | `AgriculturalInput`; `CropProductApplicationRule` with jurisdiction, authorisation reference, maximum rate, PHI and REI | Registration number and active ingredient on the input; register import |
| Assurance | Compliance packs: GLOBALG.A.P. IFA v6 F&V, Codex HACCP, ISO 9001, EUDR (`src/Application/Common/Compliance/ComplianceStandardPackCatalog.cs`) | No African national standard or export-regulator pack |
| Land | `LandTenureRecord` with type Freehold, Leasehold, Customary, Licence, Sharecropping, Other, free-text reference | Mailo (Uganda); instrument kind (offer letter, A1/A2 permit, CCRO, certificate of occupancy) |
| Data residency | `TenantPlacement.ResidencyCountry` and tenant database routing | No region outside the one droplet (task 22) |
| Money | `Money` with any three-letter currency (`src/Domain/Common/Money.cs`); `Tax` as name and percentage; tax identifier on billing account and legal company | Minor-unit rules, exchange rates (tasks 09, 27), any fiscal or e-invoicing adapter |
| Language | One `Locale` per tenant | No translated resources in the backend |
| Offline | Sync push and pull (`src/Application/Sync/`) | Nothing specific found to add |

## Proposed follow-up briefs, in priority order

1. **Data residency and registrations for Africa.** Get local legal opinions on
   Zambia s.70 (and whether any categories are prescribed), Botswana's
   commencement and transfer clauses, and Tanzania's transfer application.
   Decide the hosting answer: an in-country host for Zambia, a second region,
   or no Zambian launch until resolved. Produce a register of MurimiOS's own
   filings (ODPC Kenya, NITA-U Uganda, PDPC Tanzania, ODPC Zambia, POTRAZ
   Zimbabwe, information officer South Africa) with renewal dates. Mostly
   owner and legal work; the code part is only routing tenants by
   `ResidencyCountry` once a second location exists.
2. **Fiscal e-invoicing interface.** Like task 28 for payments: one
   `IFiscalInvoicingProvider` port in Application, an invoice clearance record
   (provider, status, government invoice number, signature or QR, timestamps,
   retries through the outbox), and a sandbox adapter. Real adapters follow per
   country (eTIMS, EFRIS, Smart Invoice, FDMS, TRA, BURS). Applies to MurimiOS
   billing first, then farm sales invoices. Needs sandbox credentials from
   each revenue authority.
3. **Livestock model for African schemes.** Add arrival, tag loss and tag
   replacement events, tag pairs with colour and position, keeper and brand
   certificate numbers on holdings, a quarantine holding type, and new
   exchange types for registration and ownership change. Ship built-in
   regulatory profiles for BAITS (14-day tagging return, 2-working-day movement
   notice) and Tanzania (30-day registration). Output a printable and CSV
   BAITS return, since no API exists. Hold the South African INTERGIS and
   Kenyan profiles until those rules are final.
4. **Product register fields and imports.** Add registration number, regulator
   and active ingredients to veterinary medicines and agricultural inputs, and
   a one-off importer for published lists, starting with MAAIF Uganda's
   chemicals register and SAHPRA's veterinary list. Withdrawal periods stay
   manual: no register publishes them.
5. **Land tenure instruments.** Add `Mailo` and an instrument kind with
   issuing body, so Zimbabwe's offer letter to title deed path, Tanzania's CCRO
   and Uganda's certificate of occupancy can be recorded and superseded. Small;
   needs a migration.
6. **Export horticulture pack (Kenya and Uganda first).** A compliance pack for
   Kenyan AFA grower records and dealer traceability, Uganda's approved
   producer traceability system with out-grower registers, and South African
   PPECB fields (PUC, FBO) on harvest lots and dispatches. Needs the owner to
   confirm horticulture exporters are a target segment.
7. **Market profiles input (task 27).** Use the currencies found here: BWP,
   KES, TZS, UGX, ZAR, ZMW, and ZWG plus USD for Zimbabwe. Minor units still
   need checking against the ISO 4217 maintenance agency list.

## Questions only the owner can answer

1. Zambia: launch on schedule with an in-country host, or delay Zambia until
   the s.70 question is answered?
2. Will MurimiOS pay for local legal opinions in some or all seven countries,
   and which first?
3. Which customers come first in Africa: commercial beef and horticulture
   exporters, or smallholders and cooperatives? This decides whether briefs 3
   and 6 or language and offline work come first.
4. Should MurimiOS invoice African customers from a local entity in each
   country, or from one entity elsewhere? This decides which fiscal adapters
   MurimiOS itself needs.
5. With Botswana's EU beef exports suspended, does BAITS integration still
   lead, or does Kenya or Zimbabwe go first?
6. Which field languages must the PWA support at launch?
