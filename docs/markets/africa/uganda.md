# Uganda (UG): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026. Source
types and conventions are explained at the top of
[botswana.md](botswana.md#botswana-bw-verified-requirements); common MurimiOS gaps
are in [README.md](README.md#what-murimios-has-today).

## 1. Livestock identification and traceability

| Item | Finding |
| --- | --- |
| Law | **No livestock traceability law was found.** A Ministry of Finance policy brief (April 2021) states there is no traceability law and no national livestock traceability system, and calls the Cattle Trading Act (1943), Hides and Skins Act (1962) and Animal Diseases Act (2000) outdated [1]. No later bill was found on MAAIF or Parliament sites. Searched for "Uganda animal identification and traceability bill". |
| National platform | U-LITS (Uganda Livestock Identification and Traceability System) presents itself as a national platform supporting MAAIF, with holdings, animal, event and movement registers, farm registration through district or sub-county veterinary officers, and an offline-first mobile app. Species: cattle, goats, sheep, pigs, poultry. It does not say registration is mandatory, and its developer page gives no API detail [2] (S, operator not named as government). |
| Export meat | MAAIF sanitary standards for meat export: animals ear-tagged at selection, health certificate from the district veterinary officer to move to quarantine, at least 30 days' quarantine with foot-and-mouth tests, and carcass labels linked by barcode to the animal's RFID tag [3]. |
| Movement | The district veterinary officer's health certificate is the movement document in the export chain [3]. A general movement permit rule was **not confirmed** from an official page. |

**MurimiOS today.** A quarantine period is not modelled; holdings can be typed
`External` but not `Quarantine` (`src/Domain/LivestockHolding/LivestockHoldingType.cs`).

## 2. Veterinary medicines

The National Drug Authority (NDA) publishes a "National Drug Register of Uganda,
Veterinary Medicines" as PDF, with editions found for February 2022, March 2024
and July 2024. Columns in the title row include the NDA registration number,
licence holder and local technical representative [4] (search results only; the
PDFs could not be opened from here). Withdrawal periods: **not found**.

## 3. Crop protection products

| Item | Finding |
| --- | --- |
| Law and authority | Agricultural Chemicals (Control) Act, 2006; MAAIF registers agricultural chemicals (s.4) [5]. |
| Register | MAAIF publishes an "Agricultural Chemicals Register for Uganda" as PDF, "as at 6 October 2021": about 700 products with registration date, registration number in the form `UgC/YEAR/SEQUENCE/category`, trade name, active ingredients and concentration, registrant, and local agent. Categories include insecticide, herbicide, fungicide, fertiliser, biological control agent and others. No expiry column [5]. A newer edition: **not found**. |

**MurimiOS today.** This is the most usable national register found across the
seven countries; a one-off parse of the PDF would seed product names, active
ingredients and registration numbers. `AgriculturalInput` has no fields for
them yet (`src/Domain/AgriculturalInput/AgriculturalInput.cs`).

## 4. Farm assurance and export schemes

Fruit and vegetable exporters register with the Department of Crop Inspection
and Certification after an SPS readiness assessment by the apex association
Hortifresh; they must show a packhouse and nucleus farm or contracted growers,
a URA TIN, and a REX number for EU exports. **An approved producer traceability
system is mandatory**: without one a company is not registered, and losing it is
a suspension ground. Phytosanitary certificates are electronic (ePhyto) [6].

**MurimiOS today.** Harvest lot traceability exists; there is no out-grower
(contract farmer) register tied to an exporter, no packhouse entity, and no REX
number field.

## 5. Land tenure

Four tenure systems: customary, freehold, mailo and leasehold (Land Act, s.2).
Certificates: certificate of customary ownership; certificate of occupancy for
lawful or bona fide occupants on registered land; freehold certificate of title
from the Registrar of Titles [7].

**MurimiOS today.** `LandTenureType` has no `Mailo`
(`src/Domain/LandTenureRecord/LandTenureType.cs`), and no way to record a tenant
by occupancy on someone else's mailo title. `Other` plus notes is the only
workaround.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Data Protection and Privacy Act, 2019 [8]. |
| Regulator | Personal Data Protection Office under NITA-U, independent in its functions (ss.4 and 5) [8]. |
| Registration | NITA-U keeps a data protection register of every person, institution or public body collecting or processing personal data (s.29) [8]. In 2025 the Office addressed whether offshore entities must register [9] (S, search result only). |
| Transfers abroad | A Ugandan-based controller processing or storing data abroad must ensure the other country has adequate protection at least equivalent to the Act, or have the data subject's consent (s.19) [8]. |
| Localisation | None found. |

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currency | Ugandan shilling, UGX [10] (S). Minor units not confirmed from ISO; the shilling is used without decimals in practice (not sourced). |
| EFRIS | All VAT-registered taxpayers must use URA's Electronic Fiscal Receipting and Invoicing Solution; the Commissioner can extend it by gazette notice (Tax Procedures Code Act s.73A). System-to-system integration is through an API connection set up with URA [11]. |

**MurimiOS today.** No EFRIS adapter.

## 8. Languages

English is the official language (Constitution art. 6(1)) [12] (S). Swahili's
status as a second official language was **not confirmed** this session.
Luganda and other regional languages are needed in the field (not sourced).

## 9. Connectivity

U-LITS built its farmer app offline-first, which indicates the expected field
conditions [2] (S). No country figure found [13] (S).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | Ministry of Finance, [Policy Brief 135 (April 2021)](https://archive.finance.go.ug/sites/default/files/Publications/Revised%203%20Policy%20Brief%20135.pdf) | P | 2026-12-14 |
| 2 | U-LITS, [Uganda Livestock Identification & Traceability System](https://u-lits.com/) | S | 2026-12-14 |
| 3 | MAAIF, [Sanitary Standards for Meat Export from Uganda](https://www.agriculture.go.ug/?p=2234) | P | 2026-12-14 |
| 4 | NDA, [National Drug Register of Uganda, Veterinary Medicines, July 2024](https://www.nda.or.ug/wp-content/uploads/2024/07/NATIONAL-DRUG-REGISTER-OF-UGANDA-VETERINARY-MEDICINES-JULY-2024.pdf) (could not be opened) | P | 2026-12-14 |
| 5 | MAAIF, [Agricultural Chemicals Register for Uganda (PDF)](https://www.agriculture.go.ug/wp-content/uploads/2021/10/Agricultural-Chemicals-Register-for-Uganda.-MAAIF.pdf) | P | 2026-12-14 |
| 6 | MAAIF, [Export of Fruits and Vegetables](https://www.agriculture.go.ug/fruits-and-vegetables-export/) | P | 2026-12-14 |
| 7 | ULII, [Land Act](https://ulii.org/en/akn/ug/act/1998/16/eng@2023-12-31) | P | 2026-12-14 |
| 8 | ULII, [Data Protection and Privacy Act, 2019](https://ulii.org/akn/ug/act/2019/9/eng@2019-05-03/source) | P | 2026-12-14 |
| 9 | DLA Piper, [Uganda regulator clarifies requirements for offshore entities](https://privacymatters.dlapiper.com/2025/08/uganda-data-protection-regulator-clarifies-compliance-requirements-for-offshore-entities) (search result only) | S | 2026-12-14 |
| 10 | National Bank of Belgium, [ISO 4217 codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 11 | URA, [EFRIS](https://ura.go.ug/en/efris/) | P | 2026-12-14 |
| 12 | Wikipedia, [Linguistic rights in African constitutions](https://en.wikipedia.org/wiki/List_of_linguistic_rights_in_African_constitutions) | S | 2026-12-14 |
| 13 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
