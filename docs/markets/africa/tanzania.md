# Tanzania (TZ): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026. Source
types and conventions are explained at the top of
[botswana.md](botswana.md#botswana-bw-verified-requirements); common MurimiOS gaps
are in [README.md](README.md#what-murimios-has-today). Laws below apply to
Mainland Tanzania unless stated; Zanzibar was not researched.

## 1. Livestock identification and traceability

| Item | Finding |
| --- | --- |
| Law | Livestock Identification, Registration and Traceability Act, 2010 (Act 12 of 2010), Mainland only [1] (S, full-text reproduction). FAOLEX also holds the text [2] (search result only). |
| Species | Farm animals kept for socio-economic value; herds of cattle, goats, camels, donkeys and horses, and flocks of poultry and sheep are named; regulations fix the list [1]. |
| Who registers | Owners and operators of premises keeping, rearing, processing or marketing livestock; owners in compulsory identification areas; registration through the Village Council where animals are kept; buyers of livestock unless for slaughter [1]. |
| Identifiers | Approved devices from the local livestock identification officer, fitted under veterinary supervision; a numbering system set by the Minister for individual or group IDs; brands. Complementary systems are allowed but cannot replace the national one [1]. |
| Events | Birth, insemination, tagging or retagging, tag loss, death, dispatch, introduction, product dispatch and arrival [1]. |
| Deadlines | Acquired livestock registered within 30 days. Abattoirs, markets and quarantine stations submit identification records within 72 hours. Other periods are left to regulations [1]. |
| National database | National Livestock Identification, Registration and Traceability Registry, which may be computerised and web-based [1]. Its current form, and any interface: **not found**. |
| Movement documents | Livestock to market, slaughter or export moves with "prescribed documentation" set by regulations [1]. The regulations were **not found**. |

**MurimiOS today.** Insemination exists as a reproduction event
(`src/Domain/LivestockReproductionEvent/`); births, deaths and sales are
movements. Missing: tag loss and retagging events, village council
registration reference, the 30-day and 72-hour deadlines.

## 2. Veterinary medicines

The regulator and a published register were **not confirmed**. TMDA appears as
the medicines regulator in search results, but no TMDA veterinary product
register came back for `site:tmda.go.tz` [3] (search result only).

## 3. Crop protection products

| Item | Finding |
| --- | --- |
| Law | Plant Health Act, 2020 (Cap. 133), in force 1 February 2021 [4]. |
| Authority | Tanzania Plant Health and Pesticides Authority (TPHPA); its Director General is the Registrar of Pesticides [4]. |
| Register | The Registrar must keep a register of pesticides and dealers (s.13(2)(c)). The Act requires gazetting only of banned or restricted pesticides (s.52(2)); it does not require the register to be published [4]. A published register: **not found**. |

## 4. Farm assurance and export schemes

**Not found** from official sources. Searched TPHPA export registration and
Tanzanian horticulture export standards.

## 5. Land tenure

| Item | Finding |
| --- | --- |
| Village land | Managed by the village council as trustee; divided into communal village land, land under customary occupation, and land available for allocation. The village gets a *certificate of village land* [5]. |
| Customary right of occupancy | Granted by the village council, certificate (CCRO) signed by council chair and secretary and registered by the District Land Officer; indefinite for citizens or up to 99 years (ss.22 to 30) [5]. |
| Derivative rights | Leases, subleases, licences and usufructuary rights carved out of a right of occupancy, mostly needing council approval; Class A grants up to 5 ha and 5 years [5]. |
| Registers | The village land register, kept by the village executive officer [5]. |
| General land | Granted rights of occupancy under the Land Act, 1999 exist [6] (search result only); not read. |

**MurimiOS today.** `Customary`, `Leasehold` and `Licence` map well; a CCRO
number fits `Reference`. Derivative rights would be a second tenure record on
the same field.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Personal Data Protection Act, No. 11 of 2022 (Cap. 44), and the Personal Data Protection (Personal Data Collection and Processing) Regulations, 2023 (GN 449C) [7]. |
| Regulator | Personal Data Protection Commission [7]. |
| Registration | Nobody may collect or process personal data without registering with the Commission (reg. 4); five-year validity; renew within three months before expiry [7]. |
| Transfers abroad | An application to the Commission showing a ratified international agreement, a bilateral agreement, or a contract with the recipient; decided within 14 days; may be refused if the recipient country lacks adequate protection (regs. 20 and 21) [7]. |
| Localisation | None found. |

**Effect on hosting.** An EU droplet means each transfer is applied for and
contracted. Plan the application before onboarding.

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currency | Tanzanian shilling, TZS [8] (S). Minor units not confirmed. |
| Fiscal devices | TRA requires electronic fiscal devices (EFD). Under the Tax Administration Act 2015 a second phase covers non-VAT traders with annual turnover from TZS 11 million and selected sectors. Devices include electronic signature devices for computer-generated invoices; data goes to TRA automatically. No API is published on the page; virtual fiscal devices (VFD) are listed with suppliers but not defined [9]. |

**MurimiOS today.** No EFD or VFD adapter.

## 8. Languages

Kiswahili is essential in the field; English for business and law. **Not
sourced** from the constitution this session.

## 9. Connectivity

No reliable country figure found [10] (S).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | Laws of Tanzania, [Livestock Identification, Registration and Traceability Act](https://www.tanzanialaws.com/livestock-identification-registration-and-traceability-act/) | S | 2026-12-14 |
| 2 | FAOLEX, [Act 12 of 2010 (PDF)](https://faolex.fao.org/docs/pdf/tan97294.pdf) (search result only) | P | 2026-12-14 |
| 3 | Search `site:tmda.go.tz registered veterinary products`, no TMDA result | none | 2026-12-14 |
| 4 | TanzLII, [Plant Health Act, 2020 (PDF)](https://media.tanzlii.org/media/legislation/853/source_file/f9a09f81b018caf3/2020-4.pdf) | P | 2026-12-14 |
| 5 | TanzLII, [Village Land Act](https://tanzlii.org/en/akn/tz/act/1999/5/eng@2023-12-31) | P | 2026-12-14 |
| 6 | TanzLII, [Land Act, 1999](https://tanzlii.org/akn/tz/act/1999/4/eng@2019-11-30/source.pdf) (search result only) | P | 2026-12-14 |
| 7 | Attorney General's Chambers, [Personal Data Protection (Collection and Processing) Regulations, 2023](https://oagmis.agctz.go.tz/portal/legislation/1350/download) | P | 2026-12-14 |
| 8 | National Bank of Belgium, [ISO 4217 codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 9 | TRA, [Know about e-fiscal devices](https://tra.go.tz/page/know-about-e-fiscal-devices-efd) | P | 2026-12-14 |
| 10 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
