# Zimbabwe (ZW): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026. Source
types and conventions are explained at the top of
[botswana.md](botswana.md#botswana-bw-verified-requirements); common MurimiOS gaps
are in [README.md](README.md#what-murimios-has-today). The seed tenants in
`tools/SeedData` are on `Africa/Harare`, so this market is the one MurimiOS
already assumes.

## 1. Livestock identification and traceability

| Item | Finding |
| --- | --- |
| Brands | Brands Act [Chapter 19:03]. Owners apply to the Registrar of Brands or a district deputy registrar; the Registrar allots the brand, issues a certificate of registration, keeps registers by class of animal, and publishes an annual Brand Directory. Covers horses, donkeys, mules, cattle, sheep and goats. Ear tags and tattoos are *not* brands under this Act [1]. Brand fees were amended in 2024 (S.I. 9 of 2024) [2] (search result only). |
| Compulsory cattle branding | All cattle over six months, except pedigree and dairy cattle, must be branded, citing the Animal Health (Livestock and Identification) (Cattle) Regulations, 2003 [3] (S, newspaper). The 2003 regulations themselves were **not found** online. |
| National digital system | The Directorate of Veterinary Services announced a digital livestock system in 2025: each owner gets a stock card with a serial number and unique code linked to a database holding health, breeding, sales and movement permit records. Species: cattle, goats, sheep, poultry, dogs and donkeys [4] (S). System name, legal basis, whether it is mandatory and any interface: **not found**. Searched for DVS and Ministry of Lands pages; none came back. |
| Movement permits | Animal Health (Movement of Cattle and Pigs) Regulations, 1984 (S.I. 280 of 1984) under the Animal Health Act [Chapter 19:01]: DVS movement permit, inspection before moving, cattle dipped and tick-free, no movement out of quarantine or foot-and-mouth red zones. DVS and police check permits at roadblocks [5] (S, state newspaper). |
| Imports | Animal Health (Import) Regulations, 1989 (S.I. 57 of 1989): import permits from the Director of Veterinary Services for listed animals and products [6]. |
| Earlier scheme | A cattle traceability scheme was presented at ICAR in 2015 [7] (search result only); its current status is unknown. |

**MurimiOS today.** Brand marks can be stored as identifiers with a namespace
(`src/Domain/LivestockSubject/LivestockIdentifier.cs`). Missing: brand
certificate number and its owner, dipping records as a movement precondition
(health events have only Observation, Diagnosis, Vaccination, Test and Procedure
in `src/Domain/LivestockSubject/LivestockHealthEventType.cs`; dipping would be a
Procedure with no structure), and a permit check before a movement is recorded.

## 2. Veterinary medicines

| Item | Finding |
| --- | --- |
| Regulator | Medicines Control Authority of Zimbabwe (MCAZ) registers veterinary medicines; registration guidelines are on FAOLEX [8]. |
| Register | MCAZ runs an online Veterinary Medicines Register at `onlineservices.mcaz.co.zw` [9]. The page could not be opened from here, so its fields, export options and whether it shows withdrawal periods are **unknown**. |
| Withdrawal periods | **Not found.** |

## 3. Crop protection products

| Item | Finding |
| --- | --- |
| Law | Pesticides Regulations, 2012 (S.I. 144 of 2012) [10] (search result only). |
| Register | The Department of Research and Specialist Services publishes a PDF "registered pesticides active ingredients in Zimbabwe", undated [11]. It lists active ingredients, not products, as far as the title shows. FAO's toolkit points to the same page [12]. |

**MurimiOS today.** As for all markets: manual per-jurisdiction rules in
`CropProductApplicationRule`; no import of a national list.

## 4. Farm assurance and export schemes

**Not found** from official sources: no Zimbabwe national GAP standard or
export inspection record rules were confirmed. Searched Plant Quarantine
Services, horticulture export registration and ZimGAP. IPPC reports a 2025
phytosanitary capacity evaluation [13] (search result only).

## 5. Land tenure

| Instrument | Finding |
| --- | --- |
| Land reform holdings | Offer letters, A2 permits, 99-year leases, A1 settlement permits, A1 temporary permits and ALSA leases are all used as tenure documents [14] (S). |
| Title deeds | A One Stop Centre in Harare, launched by the Ministry of Lands, Agriculture, Fisheries, Water and Rural Development with the Justice ministry, issues title deeds to holders of valid tenure documents; USD 10 processing fee; surveyed farms paid in cash processed in about four days (article dated 19 May 2025) [14] (S). |
| 2026 changes | Government is returning 67 BIPPA-protected farms, restoring 840 misallocated farms and letting 409 remaining white farmers buy land they occupy (August 2026) [15] (S). |

**MurimiOS today.** `LandTenureType` has `Leasehold`, `Licence` and `Other`
(`src/Domain/LandTenureRecord/LandTenureType.cs`) but no notion of the
instrument (offer letter, A1 permit, A2 permit, 99-year lease, title deed), and
holders move from one to another. This is the one country where a tenure
*instrument* field matters.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Cyber and Data Protection Act [Chapter 12:07] (Act 5 of 2021) [16]. |
| Regulator | POTRAZ is designated the Data Protection Authority (s.5) [16]. |
| Licensing | Data controllers need a POTRAZ licence under S.I. 155 of 2024: Form DP1, 12-month validity, renew three months before expiry, four tiers by number of data subjects (Tier 1 from 50 to 1,000; Tier 4 above 500,000), and a certified Data Protection Officer [17] (S). Fee amounts **not found** in the source read. |
| Transfers abroad | Section 28: only to a country or organisation with an adequate level of protection; section 29 allows exceptions including the data subject's unambiguous consent and contract performance [16]. |
| Localisation | None in the Act as read; the licence application asks whether data is stored in Zimbabwe or elsewhere [17] (S). |

**Effect on hosting.** MurimiOS would itself need a POTRAZ licence once it
controls data on 50 or more Zimbabwean data subjects, and the tenant farms using
it may each need one. An EU droplet needs an adequacy argument or consent.

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currencies | Zimbabwe Gold (ZWG) replaced ZWL on 25 June 2024 in ISO 4217 [18] (S). The US dollar remains in everyday use; in February 2026 the Reserve Bank dropped its fixed 2030 date for ending the multi-currency system and said USD contracts continue to be paid in USD [19] (S). |
| Fiscalisation | All VAT-registered operators must fiscalise (S.I. 104 of 2010), and section 90 of the Income Tax Act extends fiscalisation to all taxpayers. Sales go to ZIMRA's Fiscalisation Data Management System (FDMS) in real time, either through a fiscal device or virtual fiscalisation; ZIMRA publishes the API free on its website [20]. |

**MurimiOS today.** No FDMS adapter. Dual-currency reporting needs task 09
(exchange rates) and task 27 (market profiles).

## 8. Languages

The constitution recognises many official languages; the summary opened did not
quote the Zimbabwe article [21] (S). English, Shona and Ndebele are the practical
minimum (not sourced).

## 9. Connectivity

No reliable country figure found [22] (S).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | ZimLII, [Brands Act [Chapter 19:03]](https://www.zimlii.org/akn/zw/act/ord/1900/4) | P | 2026-12-14 |
| 2 | Veritas, [S.I. 9 of 2024 Brands (Fees) (Amendment) Regulations](https://veritaszim.net/sites/veritas_d/files/SI%202024-009%20Brands%20%28Fees%29%20%28Amendment%29%20Regulations%2C%202024%20%28No.%207%29.pdf) (search result only) | P | 2026-12-14 |
| 3 | The Manica Post, [Cattle branding mandatory](https://www.manicapost.co.zw/cattle-branding-mandatory/) | S | 2026-12-14 |
| 4 | Zawya, [Zimbabwe launches digital livestock tracking system](https://www.zawya.com/en/world/africa/zimbabwe-launches-digital-livestock-tracking-system-to-boost-transparency-and-national-food-security-onk4gf1j) | S | 2026-12-14 |
| 5 | The Herald, [Farmers must comply with DVS livestock movement](https://www.herald.co.zw/?p=619858) | S | 2026-12-14 |
| 6 | FAOLEX, [Animal Health (Import) Regulations, 1989](https://faolex.fao.org/docs/pdf/zim33432.pdf) | P | 2026-12-14 |
| 7 | ICAR, [Zimbabwe Cattle Traceability Scheme](https://old.icar.org/wp-content/uploads/2015/09/Zimbabwe_Cattle_Traceability_Scheme.pdf) (search result only) | S | 2026-12-14 |
| 8 | FAOLEX, [MCAZ veterinary registration guideline](https://faolex.fao.org/docs/pdf/ZIM224559.pdf) (search result only) | P | 2026-12-14 |
| 9 | MCAZ, [Veterinary Medicines Register](https://onlineservices.mcaz.co.zw/onlineregister/frmVetRegister.aspx?ctl00_ContentPlaceHolder2_RadGrid1ChangePage=5_20) (could not be opened) | P | 2026-12-14 |
| 10 | Ecolex, [Pesticides Regulations, 2012 (S.I. 144 of 2012)](https://www.ecolex.org/details/legislation/pesticides-regulations-2012-si-no-144-of-2012-lex-faoc170071/) (search result only) | P | 2026-12-14 |
| 11 | DR&SS, [Registered pesticides active ingredients in Zimbabwe](https://www.drss.gov.zw/index.php/examinations/category/6-registered-pestcides-active-ingrediets-in-zimbabwe) | P | 2026-12-14 |
| 12 | FAO, [Pesticide Registration Toolkit: registrations elsewhere, Africa](https://www.fao.org/pesticide-registration-toolkit/information-sources/registrations-elsewhere/africa/en) | P | 2026-12-14 |
| 13 | IPPC, [Zimbabwe concludes evaluation of national phytosanitary system](https://www.ippc.int/en/news/zimbabwe-concludes-evaluation-of-national-phytosanitary-system-starts-developing-strategy-to-enhance-plant-health/) (search result only) | P | 2026-12-14 |
| 14 | Legal 500, [The One Stop Centre for title deeds initiative](https://www.legal500.com/intelligence/zimbabwe/real-estate-and-construction/the-one-stop-centre-for-title-deeds-initiative-enhancing-land-tenure-security-and-productivity-in-zimbabwe) | S | 2026-12-14 |
| 15 | Al Jazeera, [Zimbabwe's land reform enters a new chapter](https://aljazeera.com/news/2026/8/13/zimbabwes-land-reform-enters-a-new-chapter) | S | 2026-12-14 |
| 16 | ZimLII, [Cyber and Data Protection Act [Chapter 12:07]](https://zimlii.org/akn/zw/act/2021/5/eng@2022-03-11/source) | P | 2026-12-14 |
| 17 | DLA Piper Africa, [A quick-start guide to Zimbabwe's data protection regulations](https://www.dlapiperafrica.com/zimbabwe/insights/2024/A-Quick-Start-Guide-to-Zimbabwes-Data-Protection-Regulations) | S | 2026-12-14 |
| 18 | National Bank of Belgium, [ISO 4217 codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 19 | Nehanda Radio, [RBZ abandons 2030 multi-currency deadline](https://nehandaradio.com/2026/02/27/rbz-abandons-2030-multi-currency-deadline-unveils-new-zig-banknotes/) | S | 2026-12-14 |
| 20 | ZIMRA, [Fiscalisation explained](https://www.zimra.co.zw/domestic-taxes/corporate/fiscalisation-explained) | P | 2026-12-14 |
| 21 | Wikipedia, [Linguistic rights in African constitutions](https://en.wikipedia.org/wiki/List_of_linguistic_rights_in_African_constitutions) | S | 2026-12-14 |
| 22 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
