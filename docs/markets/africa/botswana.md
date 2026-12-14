# Botswana (BW): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026.

How to read this file:

- Every claim cites a numbered source in the table at the end. Each source has
  an access date and a type: **P** is a primary source (government, regulator,
  or the text of a law as published by a legal information institute or
  FAOLEX), **S** is a secondary source (law firm, news, vendor, NGO).
- "Not found" means a search was run and nothing reliable came back. The search
  is described so the next person does not repeat it.
- "MurimiOS today" cites code as it stood on `main` at commit `88e95e7`. The
  common gaps that apply to every country are explained once in
  [README.md](README.md#what-murimios-has-today); this file only adds what is
  specific to Botswana.

## 1. Livestock identification and traceability

**System.** The Botswana Animal Identification and Traceability System (BAITS),
run by the Department of Veterinary Services (DVS) [1][2].

| Item | Finding |
| --- | --- |
| Who must use it | Livestock keepers. Keeper registration needs a national ID (Omang) or residence permit; holding registration needs fencing, water, handling facilities and geo-coordinates [2]. Citizens and non-citizens may get online access [1]. |
| Species | Cattle. The farmer guideline names no other species [2]. |
| Events reported | Keeper and holding registration; brand registration, renewal, cancellation and transfer; tagging returns; arrivals at a new holding; movement permits; change of ownership between registered keepers; mortality (including slaughter for ceremonies); tag replacement [2]. The online service page also lists veterinary drug treatments and lost animals [1]. |
| Deadlines | Tag within three months of birth. Submit tagging returns within 14 days of tagging. Request a movement at least 2 working days before it happens. Keeper card issued within 7 working days [2]. |
| Identifier format | RFID electronic ear tag is the primary identifier. A matching analogue (visual) tag carries "BW" and the ministry logo, and its last 8 digits must match the electronic tag. Yellow tags for local cattle, red for imported. Boluses from the older system are returned to DVS [2]. The full electronic tag number format is **not found** in the pages read. |
| Electronic interface | Keepers file returns, arrivals, movement requests, transfers and mortality online at `www.baits.gov.bw`; a transfer needs both keepers' logins and the buyer accepts or rejects it [2]. The movement permit page points to `www.baits2.gov.bw` [3]. **No published machine-to-machine API or file format was found.** Searched gov.bw, the BAITS guideline PDF and the BAITS service pages. |
| Movement permits | Issued by DVS district offices, BAITS cafés or agents, or online. Need an original brand certificate and keeper ID card; exports also need the destination country's import conditions. Usually one working day [3]. |
| Export context | The EU suspended all Botswana beef imports from zones BW-1, BW-2, BW-3 and BW-5 after a foot-and-mouth outbreak confirmed on 1 April 2026 (Implementing Regulation (EU) 2026/914) [4] (S, summarises an EU act). The EU's original act was not opened. |

**MurimiOS today.** Animals, identifiers, holdings and movements exist
(`src/Domain/LivestockSubject/`, `src/Domain/LivestockHolding/`), and a versioned
regulator profile can carry deadlines (`src/Domain/LivestockRegulatoryProfile/`).
Specific gaps for BAITS: there is no movement type for *arrival* or *tag
replacement*, no lost-animal event, no keeper (person) registration number or
brand certificate on the holding, and no check that the analogue tag's last 8
digits match the RFID number. The built-in regulator profiles cover Scotland and
ICAR only (`src/Application/Common/Livestock/LivestockRegulatoryDefaults.cs`).
Without a published BAITS interface, an export would be a printable or CSV
return the keeper uploads by hand.

## 2. Veterinary medicines

| Item | Finding |
| --- | --- |
| Regulator | Botswana Medicines Regulatory Authority (BoMRA) registers veterinary medicinal products through its BRIMS system; marketing authorisations last 5 years [5]. |
| Register | BoMRA states that it publishes the register of approved veterinary products on `www.bomra.co.bw` [5]. The register itself and its format (PDF, spreadsheet or search) were **not found**. Searched bomra.co.bw downloads for "register". |
| Withdrawal periods | The BoMRA veterinary page does not state withdrawal-period rules; it says certain substances are prohibited in food-producing animals and refers to Statutory Instruments 76 of 2020 and 103 of 1987 [5]. Those instruments were not opened. |

**MurimiOS today.** `VeterinaryMedicine` stores a free-text name, active
ingredient and meat and milk withdrawal values per farm
(`src/Domain/VeterinaryMedicine/VeterinaryMedicine.cs`). There is no field for
the BoMRA registration number and no way to load a national register.

## 3. Crop protection products

| Item | Finding |
| --- | --- |
| Authority | The Division of Plant Protection, Department of Crop Production, licenses the sale, import, distribution, manufacture and commercial use of agrochemicals [6]. The governing law is the Agrochemicals Act, Chapter 35:09, and its regulations [7]. |
| Register as data | **Not found.** The licence page names no product register [6]. A 2009 register copy is held by a university site, not the government (S) [8]. |

**MurimiOS today.** `CropProductApplicationRule` has a jurisdiction and an
authorisation reference per product rule
(`src/Domain/CropProductApplicationRule/`), so Botswana-specific rates and
pre-harvest intervals can be entered by hand. `AgriculturalInput` has no
registration number or active-ingredient field.

## 4. Farm assurance and export schemes

Beef export to the EU depended on BAITS traceability and EU-approved disease
zones; that trade is suspended for now [4] (S). No Botswana-specific
horticulture or farm-assurance scheme was found. Searched gov.bw and general
search for "Botswana GLOBALG.A.P." and "Botswana export horticulture standard".

**MurimiOS today.** The compliance pack catalogue has GLOBALG.A.P. IFA v6 fruit
and vegetables, Codex HACCP, ISO 9001 and EUDR
(`src/Application/Common/Compliance/ComplianceStandardPackCatalog.cs`). Nothing
Botswana-specific.

## 5. Land tenure

| Tenure | Finding |
| --- | --- |
| Tribal land, customary grant | Allocated by Land Boards; holders get a customary plot certificate [9]. |
| Tribal land, common law lease | A Motswana adult can convert a customary grant to a 99-year common law lease through a Land Board, taking about three months [9]. |
| State land and freehold | Exist, but no official page describing farm use was opened. Searched gov.bw "state land" and "freehold"; only academic sources came back. |

**MurimiOS today.** `LandTenureType` has `Customary`, `Leasehold` and
`Freehold` (`src/Domain/LandTenureRecord/LandTenureType.cs`), which covers the
three. The Land Board plot or lease number fits the free-text `Reference`.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Data Protection Act, 2024 (Act 18 of 2024), enacted 29 October 2024, repealing the 2018 Act that never came into force [10] (S). The Bill text was read [11] (S-hosted copy of the official Bill). The commencement date was **not found**. |
| Regulator | Information and Data Protection Commission [11]. |
| Registration | The Bill text read contains **no general controller registration duty**. Controllers keep a record of processing (cl. 60), notify the Commission of a voluntary DPO (cl. 69) and report breaches within 72 hours where feasible (cl. 63) [11]. |
| Transfers abroad | Under cl. 75 a transfer to a third country needs both a Commission adequacy decision and a ministerial order in the Gazette designating the transfer; clauses 76 to 79 (safeguards, binding corporate rules, derogations) were not read [11]. A foreign controller must appoint a representative in Botswana in some cases [10] (S). |

**Effect on hosting (task 22).** If the Act is in force and no adequacy order
names the hosting country, storing Botswana customers' personal data on an EU
droplet may need one of the clause 76 to 79 routes. Ask a Botswana lawyer before
onboarding Botswana tenants.

**MurimiOS today.** `TenantPlacement` records a `ResidencyCountry` and region
per tenant (`src/Domain/TenantPlacement/TenantPlacement.cs`), but there is one
droplet and no African region (task 22).

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currency | Botswana pula, ISO code BWP [12]. Minor units were not confirmed from an ISO publication (the list opened gives codes only). |
| E-invoicing | The Tax Administration Act, 2026 (Act 14 of 2026) s.15 requires invoices to be issued through an electronic billing system, and regulation 34 of S.I. 90 of 2026 starts the system nine months after the Act commenced on 1 July 2026, that is **1 April 2027** [13] (S, quoting the Act and regulations). The BURS original was not opened, and how software connects is not yet published. |

**MurimiOS today.** `Money` accepts any three-letter code and does not know
decimal places (`src/Domain/Common/Money.cs`). There is no fiscal or
e-billing adapter. Billing customers in Botswana from April 2027 will need one.

## 8. Languages

English and Setswana are expected; **not confirmed** from the constitution in
this session. The page that summarises African constitutions has no Botswana
entry [14] (S).

**MurimiOS today.** One `Locale` per tenant
(`src/Domain/TenantRegionalSettings/TenantRegionalSettings.cs`); no translated
resources exist in the backend.

## 9. Connectivity

Keepers without internet use BAITS cafés and agents, which tells us DVS expects
low connectivity on farms [1][3]. No country coverage figure was found in the
GSMA report opened [15] (S).

**MurimiOS today.** Offline push and pull sync exists (`src/Application/Sync/`).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | gov.bw, [User application, BAITS](https://www.gov.bw/animal-husbandry/user-application-botswana-animal-identification-and-traceability-system-baits) | P | 2026-12-14 |
| 2 | gov.bw, [BAITS Farmers Guidelines (PDF)](https://www.gov.bw/sites/default/files/2020-03/(BAITS)%20Farmers%20Guidelines%20Scope.pdf) | P | 2026-12-14 |
| 3 | gov.bw, [Issuance of livestock permit](https://www.gov.bw/animals-and-plants/issuance-livestock-permit?page=0) | P | 2026-12-14 |
| 4 | AGRINFO, [Foot and mouth: suspension of beef from Botswana](https://agrinfo.eu/book-of-reports/foot-and-mouth-suspension-of-beef-from-botswana/) | S | 2026-12-14 |
| 5 | BoMRA, [Veterinary Medicines](https://www.bomra.co.bw/veterinary-medicines/) | P | 2026-12-14 |
| 6 | gov.bw, [Licence to sell, import, distribute, manufacture or commercially use an agrochemical](https://www.gov.bw/agrochemicals/license-sell-import-distribute-manufacture-or-commercially-use-agrochemical) | P | 2026-12-14 |
| 7 | FAOLEX, [Agrochemicals Regulations, Cap. 35:09](https://faolex.fao.org/docs/pdf/bot65794.pdf) (search result only, not opened) | P | 2026-12-14 |
| 8 | UCT, [Botswana register of agrochemicals 2009](https://health.uct.ac.za/sites/default/files/media/documents/botswana_-_register_of_agrochemicals_2009__0.pdf) (search result only) | S | 2026-12-14 |
| 9 | gov.bw, [Conversion from customary to common law](https://www.gov.bw/index.php/land-management/conversion-customary-common-law-0) | P | 2026-12-14 |
| 10 | CIPIT Strathmore, [Understanding Botswana's 2018 and 2024 Data Protection Acts](https://cipit.strathmore.edu/understanding-botswanas-2018-and-2024-data-protection-acts/) | S | 2026-12-14 |
| 11 | Michalsons (copy), [Botswana Data Protection Bill 2024](https://www.michalsons.com/wp-content/uploads/2025/02/Botswana-Data-Protection-Bill-2024.pdf) | S | 2026-12-14 |
| 12 | National Bank of Belgium, [ISO 4217 currency codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 13 | Lookuptax, [Botswana EBS mandatory 2027](https://lookuptax.com/tax-changes/botswana/ebs-mandatory-2027) | S | 2026-12-14 |
| 14 | Wikipedia, [Linguistic rights in African constitutions](https://en.wikipedia.org/wiki/List_of_linguistic_rights_in_African_constitutions) | S | 2026-12-14 |
| 15 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
