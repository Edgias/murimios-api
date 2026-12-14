# Zambia (ZM): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026. Source
types and conventions are explained at the top of
[botswana.md](botswana.md#botswana-bw-verified-requirements); common MurimiOS gaps
are in [README.md](README.md#what-murimios-has-today).

**Headline:** Zambia's data protection law requires personal data to be stored
on servers in Zambia (section 6 below). That conflicts with one EU droplet.

## 1. Livestock identification and traceability

| Item | Finding |
| --- | --- |
| Law | Animal Identification and Traceability Act, 2024 (Act 2 of 2024), which repealed the Animal Identification Act, 2010; certificates under the old Act stay valid until expiry (s.53) [1]. |
| Species | Very broad: mammals other than humans, birds, bees, fish and other aquatic animals, reptiles, amphibians, snails, and their carcasses (s.2) [1]. |
| Who registers | Owners apply for an animal identification mark (s.21); operators notify their premises to the Traceability Officer (s.20); agents register before acting for applicants (s.30) [1]. |
| Identification | Individual or group identification with a registered mark (s.12); disease-control zonal marks alongside it (s.18). **Marking specifications and the age at which animals must be identified are left to a gazette notice (s.13)**; that notice was **not found** [1]. |
| Events | Changes to certificate details within 7 days; transfer of a mark or identifying device needs prior approval; devices surrendered when no longer used [1]. |
| National database | The traceability unit keeps a database of premises and registered animals (s.5(e)); registers under s.45 [1]. Any electronic interface: **not found**. |
| Movement permits | Not created by this Act; movement, import and export permits under the Animal Health Act, 2010 are used as traceability documents (ss.11(3), 17) [1]. |

**MurimiOS today.** The model can hold a group or individual identifier and a
holding code. Missing: zonal marks, the premises notification number, and
certificate numbers for marks. Species is free text, so bees and fish do not
break anything, but nothing has been built for them.

## 2. Veterinary medicines

Zambia Medicines Regulatory Authority (ZAMRA) registers veterinary medicines
under the Medicines and Allied Substances Act, 2013 [2][3] (search results
only). A published register and withdrawal-period rules: **not found**. Searched
zamra.co.zm for "register" and "veterinary".

## 3. Crop protection products

Pesticides fall under the Zambia Environmental Management Agency through the
Pesticides and Toxic Substances Regulations [4] (search result only). A register
as data: **not found**. A 2016 list is held by a university, not the government
[5] (S, search result only).

## 4. Farm assurance and export schemes

**Not found.** Searched for Zambian export horticulture standards and plant
quarantine record requirements.

## 5. Land tenure

| Item | Finding |
| --- | --- |
| Vesting | All land vests in the President on behalf of the people (Lands Act, 1995, s.3(1)) [6]. |
| Types | *State land* (outside customary areas) and *customary areas* (s.2) [6]. |
| Leasehold | Leases of up to 99 years, renewable for up to 99 more (ss.3(6), 10) [6]. |
| Conversion | Customary holders may convert to leasehold of up to 99 years with the chief's and local authority's approval and a plan showing the land (s.8) [6]. |
| Title | Certificate of title under the Lands and Deeds Registry Act [6]. |

**MurimiOS today.** `Customary` and `Leasehold` fit; the lease term and renewal
are representable as `ValidFrom` and `ValidTo`.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Data Protection Act, 2021 (Act 3 of 2021) [7]. |
| Regulator | Office of the Data Protection Commissioner (s.4) [7]. |
| Registration | No person may control or process personal data without registering as a controller or processor (s.19). Decision within 14 days (s.20) [7]. |
| **Localisation** | **s.70(1): a controller "shall process and store personal data on a server or data centre located in the Republic." s.70(3): sensitive personal data must be processed and stored in Zambia. The Minister may prescribe categories that may be stored abroad (s.70(2))** [7]. Whether any such categories have been prescribed was **not found**. |
| Transfers abroad | With consent plus Commissioner-approved contracts or a ministerial declaration, or Commissioner approval for necessity (s.71) [7]. |

**Effect on hosting.** Read literally, serving Zambian farms from an EU droplet
breaks s.70 unless the Minister has prescribed the data categories. This needs a
Zambian legal opinion and an owner decision before launch (see README).

**MurimiOS today.** `TenantPlacement.ResidencyCountry` exists
(`src/Domain/TenantPlacement/TenantPlacement.cs`) and tenant database routing
exists, but there is no Zambian region to route to.

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currency | Zambian kwacha, ZMW (replaced ZMK) [8] (S). |
| Smart Invoice | VAT Act s.7A and S.I. 58 of 2023: every taxable supplier issues invoices through ZRA Smart Invoice; rollout from 1 July 2024, enforcement from 1 October 2024; from 1 January 2025 input VAT can be claimed only on Smart Invoice invoices; from 19 December 2025 the income-tax side covers every business. Software connects through ZRA's VSDC, a JSON REST component run on the taxpayer's server, with test and production environments [9] (S, quoting ZRA documents). ZRA's own pages were not opened. |

**MurimiOS today.** No Smart Invoice adapter.

## 8. Languages

English is the official language under the constitution [10] (S). Local
languages needed in the field: **not sourced**.

## 9. Connectivity

No reliable country figure found [11] (S).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | ZambiaLII, [Animal Identification and Traceability Act, 2024](https://zambialii.org/akn/zm/act/2024/2/eng@2024-04-18/source) | P | 2026-12-14 |
| 2 | LEAP/FAOLEX, [Guidelines for application for registration of a veterinary medicine](https://leap.unep.org/en/countries/zm/national-legislation/guidelines-application-registration-veterinary-medicine) (search result only) | P | 2026-12-14 |
| 3 | LEAP/FAOLEX, [Medicines and Allied Substances Act, 2013](https://leap.unep.org/en/countries/zm/national-legislation/medicines-and-allied-substances-act-2013-no-3-2013) (search result only) | P | 2026-12-14 |
| 4 | LEAP/FAOLEX, [Pesticides and Toxic Substances Regulations, Cap 204](https://leap.unep.org/en/countries/zm/national-legislation/pesticides-and-toxic-substances-regulations-cap-204) (search result only) | P | 2026-12-14 |
| 5 | UCT, [Zambia registered pesticides 2016](https://health.uct.ac.za/sites/default/files/media/documents/zambia_-_registered-pts_2016_.pdf) (search result only) | S | 2026-12-14 |
| 6 | ZambiaLII, [Lands Act, 1995 (PDF)](https://media.zambialii.org/media/legislation/39615/source_file/695545fbbf3fe9c2/1995-29.pdf) | P | 2026-12-14 |
| 7 | ZambiaLII, [Data Protection Act, 2021](https://zambialii.org/akn/zm/act/2021/3/eng@2021-03-24) | P | 2026-12-14 |
| 8 | National Bank of Belgium, [ISO 4217 codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 9 | Lookuptax, [Smart Invoice e-invoicing Zambia](https://www.lookuptax.com/docs/einvoicing/smart-invoice-einvoicing-zambia) | S | 2026-12-14 |
| 10 | Wikipedia, [Linguistic rights in African constitutions](https://en.wikipedia.org/wiki/List_of_linguistic_rights_in_African_constitutions) | S | 2026-12-14 |
| 11 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
