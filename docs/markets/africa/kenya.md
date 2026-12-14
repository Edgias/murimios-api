# Kenya (KE): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026. Source
types and conventions are explained at the top of
[botswana.md](botswana.md#botswana-bw-verified-requirements); common MurimiOS gaps
are in [README.md](README.md#what-murimios-has-today).

## 1. Livestock identification and traceability

**No traceability law in force yet; a bill is in progress.**

| Item | Finding |
| --- | --- |
| Status | The Ministry of Agriculture and Livestock Development published a proposed Animal Identification and Traceability Bill, 2026, revised after an April 2026 stakeholder process, for a national validation meeting on 15 July 2026 before legislative processing [1]. A post-validation text dated 13 July 2026 is on the ministry site [2]. Parliamentary progress after that: **not found**. A national LITS strategy draft was published in 2024 [3] (search result only). |
| Species (draft) | Mammals, birds, reptiles, aquatic animals, molluscs, insects and bees [2]. |
| Who registers (draft) | Owners identify and register animals in the national database and keep it updated; holdings and premises register through county directors of veterinary services [2]. |
| Identifiers (draft) | Devices, readable electronically, applied by a registered veterinarian or paraprofessional, or by a proficient owner verified by the county director within 30 days; colour coding by gazette notice; imported animals tagged within 30 days of entry [2]. |
| Deadlines (draft) | Lost device reported within 72 hours; replaced within 14 days; seller and buyer each notify the county director within 14 days of a sale. Deaths, treatments, vaccinations and movements must be reported, deadline not given [2]. |
| Database (draft) | Animal Identification and Traceability System with a central database under the Director of Veterinary Services; ownership changes may be notified electronically; personal data handled under the Data Protection Act [2]. |
| Movement permits (draft) | Issued by county directors and carry identification details; detail left to regulations [2]. The current permit rules under the Animal Diseases Act were **not read**. |

**MurimiOS today.** If the draft passes, MurimiOS would need loss and
replacement events, the 14-day sale notification for both parties, and a county
as the reporting authority (a jurisdiction finer than country). The regulator
profile has one `Jurisdiction` string, so `KE-xx` county codes fit.

## 2. Veterinary medicines

| Item | Finding |
| --- | --- |
| Regulator | Veterinary Medicines Directorate (VMD), under the Veterinary Surgeons and Veterinary Para-Professionals (VMD) Regulations, 2015 [4]. A Veterinary Practice and Veterinary Medicines Bill, 2024 was circulated for validation [5] (search result only). |
| Register | VMD publishes "All Registered Medicines" lists by category: pharmaceuticals, veterinary pesticides, biologicals, biocides, feed additives, devices, and alternative medicines, each covering registrations since VMD's inception [6]. Field names and file format were not visible on the index page. |
| Withdrawal periods | **Not found** on VMD pages read. |

## 3. Crop protection products

| Item | Finding |
| --- | --- |
| Law and authority | Pest Control Products Act (Cap. 346); Pest Control Products Board (PCPB) [7] (search result only). |
| Register | FAO's toolkit lists PCPB's site as the database of registered products [8]. The register itself was **not opened**. In June 2025 PCPB banned 77 products and restricted 202, according to press reports [9] (S, search result only). |
| Horticulture use | Growers must keep spray and chemical records and produce them on request [10]. |

## 4. Farm assurance and export schemes

| Item | Finding |
| --- | --- |
| Regulations | Crops (Horticultural Crops) Regulations, 2020, administered by the Agriculture and Food Authority (AFA) [10]. |
| Registration | Exporters need an annual export licence (July to June) after farm, packhouse and transport inspection, and an export certificate per consignment. Export nurseries register with AFA [10]. |
| Records | Growers keep seed, planting, harvest, spray and irrigation records. Dealers declare produce sources and run the **National Horticulture Traceability System** or an approved equivalent, with a recall system. Exporters file quarterly returns [10]. |
| Standards | KEBS sets national horticulture standards with AFA [10]; a draft KS 1758 revision was published in 2025 [11] (search result only). KEPHIS certifies planting material and export consignment invoices [10]. |

**MurimiOS today.** Field operations and inputs are recorded (GLOBALG.A.P. pack
controls `crop.operations.records` and `inputs.traceability` in
`src/Application/Common/Compliance/ComplianceStandardPackCatalog.cs`). Missing:
a KS 1758 pack, AFA quarterly return output, and an interface to the National
Horticulture Traceability System, whose technical form was not found.

## 5. Land tenure

The Land Registration Act, 2012 governs registration of public, private and
community land interests; the National Land Commission gazettes registration
units at county level; each unit keeps a community land register [12]. Title
types and parcel numbering were **not confirmed** (the Kenya Law page returned
no text). Community land is held under the Community Land Act, 2016 [13]
(search result only).

**MurimiOS today.** `Freehold`, `Leasehold` and `Customary` (for registered
community land) fit; parcel numbers go in `Reference`.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Data Protection Act, 2019, with the Data Protection (Registration of Data Controllers and Data Processors) Regulations, 2021 and General Regulations, 2021 [14][15]. |
| Regulator | Office of the Data Protection Commissioner (ODPC) [14]. |
| Registration | Everyone registers unless turnover is below KES 5 million **and** fewer than 10 employees **and** not in a mandatory sector (which includes direct marketing, transport and financial services). Foreign controllers processing data of people in Kenya must register. Certificates last two years. Fees: KES 4,000 small, 16,000 medium, 40,000 large, with lower renewals [14]. |
| Transfers abroad | The registration asks which countries data goes to [14]. Whether the General Regulations require local storage for any category was **not read** this session. |

**Effect on hosting.** MurimiOS must register with ODPC as a processor (and as a
controller for its own customer data) before taking Kenyan customers.

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currency | Kenyan shilling, KES [16] (S). |
| eTIMS | Everyone in business, VAT-registered or not, issues electronic tax invoices through KRA's eTIMS. Software integrates through OSCU (online) or VSCU (high-volume) system-to-system links. Buyers cannot deduct expenses or claim input VAT without valid eTIMS invoices [17]. |

**MurimiOS today.** No eTIMS adapter. Both MurimiOS's own billing of Kenyan
customers and farms' sales invoices are affected.

## 8. Languages

Kiswahili is the national language; Kiswahili and English are official
(Constitution art. 7) [18] (S).

## 9. Connectivity

No reliable country figure found [19] (S).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | Kilimo, [Proposed Animal Identification and Traceability Bill 2026, notice](https://kilimo.go.ke/wp-content/uploads/2026/06/THE-PROPOSED-ANIMAL-IDENTIFICATION-AND-TRACEABILITY-BILL-2026-Qtr.pdf) | P | 2026-12-14 |
| 2 | Kilimo, [Animal Identification and Traceability Bill 2026, post-validation text](https://kilimo.go.ke/wp-content/uploads/2026/07/ANITRAC-BILL-2026-13.07.2026-POST-PP.pdf) | P | 2026-12-14 |
| 3 | Kilimo, [LITS Strategy final draft](https://kilimo.go.ke/wp-content/uploads/2024/08/LITS-Strategy-Final-Draft.pdf) (search result only) | P | 2026-12-14 |
| 4 | Kenya Law, [VMD Regulations, 2015](https://new.kenyalaw.org/akn/ke/act/ln/2015/209/eng@2015-10-16) (search result only) | P | 2026-12-14 |
| 5 | Kenya Veterinary Board, [Veterinary Practice and Veterinary Medicines Bill, 2024](https://kenyavetboard.or.ke/sites/default/files/2024-06/THE%20VETERINARY%20PRACTICE%20BILL,%202024%20FOR%20VALIDATION.pdf) (search result only) | P | 2026-12-14 |
| 6 | VMD, [All Registered Medicines](https://vmd.go.ke/node/2201) | P | 2026-12-14 |
| 7 | Kenya Law, [Pest Control Products Act](https://new.kenyalaw.org/akn/ke/act/1982/4/eng@2022-12-31) (search result only) | P | 2026-12-14 |
| 8 | FAO, [Pesticide Registration Toolkit: registrations elsewhere, Africa](https://www.fao.org/pesticide-registration-toolkit/information-sources/registrations-elsewhere/africa/en) | P | 2026-12-14 |
| 9 | The Star, [77 pesticides banned in Kenya as 202 others restricted](https://www.the-star.co.ke/news/2025-06-23-77-pesticides-banned-in-kenya-as-202-others-restricted) (search result only) | S | 2026-12-14 |
| 10 | Kenya Law, [Crops (Horticultural Crops) Regulations, 2020](https://new.kenyalaw.org/akn/ke/act/ln/2020/118/eng@2022-12-31) | P | 2026-12-14 |
| 11 | KEBS, [DKS 1758-2:2025](https://kebs.org/wp-content/uploads/2025/03/DKS-1758_2_2025.docx) (search result only) | P | 2026-12-14 |
| 12 | LEAP/FAOLEX, [Land Registration Act, 2012](https://leap.unep.org/en/countries/ke/national-legislation/land-registration-act-2012-cap-300) | P | 2026-12-14 |
| 13 | LEAP, [Community Land Act, 2016](https://leap.unep.org/en/countries/ke/national-legislation/community-land-act-2016-no-27-2016) (search result only) | P | 2026-12-14 |
| 14 | ODPC, [Guidance note on registration](https://www.odpc.go.ke/wp-content/uploads/2024/02/ODPC-Guidance-Note-on-Registration-of-Data-Controllers-and-Data-Processors.pdf) | P | 2026-12-14 |
| 15 | ODPC, [Data Protection (General) Regulations, 2021](https://www.odpc.go.ke/wp-content/uploads/2024/03/THE-DATA-PROTECTION-GENERAL-REGULATIONS-2021-1.pdf) (search result only) | P | 2026-12-14 |
| 16 | National Bank of Belgium, [ISO 4217 codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 17 | KRA, [Learn about eTIMS](https://www.kra.go.ke/helping-tax-payers/faqs/learn-about-etims) | P | 2026-12-14 |
| 18 | Wikipedia, [Linguistic rights in African constitutions](https://en.wikipedia.org/wiki/List_of_linguistic_rights_in_African_constitutions) | S | 2026-12-14 |
| 19 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
