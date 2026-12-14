# South Africa (ZA): verified requirements

Task 26. Research only, no code changes. Researched 14 December 2026. Source
types and conventions are explained at the top of
[botswana.md](botswana.md#botswana-bw-verified-requirements); common MurimiOS gaps
are in [README.md](README.md#what-murimios-has-today).

## 1. Livestock identification and traceability

**Current law: marks, not a national electronic register.**

| Item | Finding |
| --- | --- |
| Law in force | Animal Identification Act, 2002 (Act 6 of 2002) [1]. |
| Who and which species | Owners of cattle, sheep, goats and pigs must register an identification mark, and marking is compulsory [2]. |
| Identifier | Registered mark of up to three letters or symbols, applied by hot-iron brand, freeze brand or tattoo [2]. |
| Deadlines | No age limit stated. Animals bought or received must carry the new owner's mark within two weeks [2]. |
| Registration | Registrar of Animal Identification, Department of Agriculture, Pretoria. Fee R220; 30 working days [2]. |

**Draft national identification regulations (not yet law).** Government Gazette
55507, Notice R. 7993, 6 October 2026, publishes draft "Regulations relating to
identification of animals" under the Animal Improvement Act, 1998, with 90 days
for comment (to about early January 2027) [3]. If made as drafted:

- Owners of declared animals register with the Registrar, whose records are kept
  on **INTERGIS** (Integrated Registration System and Genetic Information
  System). Records include owner ID, sex, age, tag and brand, holding, health
  status, province, magisterial district and registration date [3].
- Owners keep on-farm records of births, deaths, arrivals, transfers, medical
  treatments and withdrawal periods [3].
- Cattle tagged at birth or before 6 months, and before any move. Tag pair:
  digital plus analogue, or microchip plus analogue; analogue right ear, digital
  left ear. Colours: yellow South African-born, green imported, red for animals
  in foot-and-mouth-sensitive areas [3].
- Sheep and goats within 3 weeks of birth; pigs within 1 week; imported animals
  within 3 days of release from the port of entry [3].
- Lost tags reported within 7 days. Tags not captured in a database within 90
  days of acquisition are deactivated. Transfers recorded within 7 days, both
  owners registered on INTERGIS [3].
- Whether INTERGIS will accept submissions from third-party software is **not
  stated** in the draft as read.

**Movement permits.** Draft Animal Health Regulations under the Animal Health
Act, 2002 (Gazette 54757, Notice R. 7524, 29 May 2026, 60 days for comment)
would require a state veterinarian's permit to move cattle, equines, sheep,
goats, pigs and other listed animals, an origin and health declaration, and a
28-day isolation undertaking by the recipient [4]. Whether these were made
final after comment was **not found**.

**Industry systems.** LITS SA, hosted by the CSIR, describes animal, herd,
establishment and permit functions [5]; its operator, legal status and any API
were not stated on the page. The Red Meat Industry Services traceability
platform reached a second phase in late 2025 [6] (S).

**MurimiOS today.** Identifiers are free-text with a namespace
(`src/Domain/LivestockSubject/LivestockIdentifier.cs`), so a brand mark, an
INTERGIS ID and a tag number can each be held. Missing: tag colour and ear
position, an `Arrival` movement type and lost-tag events, the 7- and 90-day
deadlines, and an owner registration number. A movement-permit document exists
only as a generic statutory document (`src/Domain/LivestockStatutoryMovementDocument/`).

## 2. Veterinary medicines

| Item | Finding |
| --- | --- |
| Two routes | Stock remedies are registered under Act 36 of 1947 (Fertilizers, Farm Feeds, Agricultural Remedies and Stock Remedies Act) by the Registrar of Act 36 [7]. Veterinary medicines are registered under the Medicines and Related Substances Act, 1965 by SAHPRA (formerly the MCC) [8]. |
| Withdrawal periods | Set from residue-depletion data per product and label. Where no MRL is published, residues above 0.05 mg/kg are not allowed [8]. |
| Register as data | SAHPRA publishes a "Clean List of Registered Veterinary Products" as a PDF of about 250 rows: application number, registration number, product name, dosage form, company, ingredients, class. **No withdrawal-period column** and no issue date [9]. An Act 36 stock-remedy register was **not found** (searched gov.za and the old DALRRD site). |

**MurimiOS today.** Withdrawal days and hours per medicine
(`src/Domain/VeterinaryMedicine/VeterinaryMedicine.cs`); no registration number
or regulatory route (Act 36 or Act 101).

## 3. Crop protection products

| Item | Finding |
| --- | --- |
| Authority | Registrar of Act 36 of 1947, which registers agricultural remedies [7][10]. |
| Register as data | **Not found.** Searched gov.za and the DALRRD site for an agricultural remedies database. |

**MurimiOS today.** `CropProductApplicationRule` carries jurisdiction,
authorisation reference, pre-harvest interval and re-entry hours
(`src/Domain/CropProductApplicationRule/`); values are typed by hand.

## 4. Farm assurance and export schemes

- **PPECB** (Perishable Products Export Control Board) registers exporters and
  cold-chain providers, certifies cold stores and transport, and receives
  export notifications at least 24 hours before shipping, stuffing and loading
  data, and en-route temperatures every 24 hours (Board Notice 709 of 2024,
  Gazette 51903, 17 January 2025) [11].
- Consignments reference a **PUC** (production unit code) or orchard or vineyard
  number and an **FBO** number [11][12].
- Private schemes used locally (GLOBALG.A.P., SIZA) were **not confirmed** from
  official pages in this session.

**MurimiOS today.** GLOBALG.A.P. IFA v6 pack exists; harvest lots are traceable.
No PUC, FBO or PPECB fields, and no export notification output.

## 5. Land tenure

Freehold title registered in the Deeds Registry is the norm for commercial farms;
communal land held under traditional authorities and informal rights also
exist. **Not confirmed** from official pages this session: searches returned
academic and NGO sources only (for example the Registration of Deeds
Regulations, 1963 on the law library site [13]). Surveyor-General land parcel
codes were not confirmed.

**MurimiOS today.** `Freehold`, `Customary`, `Leasehold` and `Licence` cover the
main types (`src/Domain/LandTenureRecord/LandTenureType.cs`). A title deed number
and parcel code fit `Reference` and `DocumentReference` as text.

## 6. Data protection

| Item | Finding |
| --- | --- |
| Law | Protection of Personal Information Act, 2013 (POPIA) [14]. |
| Regulator | Information Regulator [14]. |
| Registration | Each responsible party has an information officer (ss.55 and 56) [14]. Registration of information officers with the Regulator is required in practice; the registration rule itself was **not read** this session. |
| Prior authorisation | Needed before transferring special or children's personal information to a third party in a country without adequate protection (s.57(1)(d)) [14]. |
| Transfers abroad | Section 72 allows transfer where the recipient is bound by adequate law, binding corporate rules or agreement, or with consent, or for a contract, among other grounds. The section text was read from a secondary copy [15] (S); the official PDF was too long to reach section 72. |
| Localisation | None found. |

**Effect on hosting.** POPIA allows an EU droplet if the hosting contract binds
the provider to adequate protection.

## 7. Money and tax invoices

| Item | Finding |
| --- | --- |
| Currency | South African rand, ZAR [16] (S). |
| Tax invoices | Full tax invoice above R5,000, abridged at R5,000 or less, none needed at R50 or less. Must be issued within 21 days of supply. Required fields: "Tax Invoice", "VAT Invoice" or "Invoice", supplier and recipient names, addresses and VAT numbers, serial number, date, description, quantity, value, VAT and consideration [17]. |
| E-invoicing | SARS consultation paper (August 2026): implementation expected to start during 2030, phased over about 36 months, large B2B first. No mandate date yet [18]. |

**MurimiOS today.** `BillingAccount` and `LegalCompany` hold a tax identifier
(`src/Domain/BillingAccount/BillingAccount.cs`,
`src/Domain/LegalCompany/LegalCompany.cs`). Whether `BillingInvoice` carries every
SARS field was not checked line by line; the 21-day issue rule is not enforced.

## 8. Languages

The constitution names official languages in section 6 [19] (S). The summary
opened lists eleven; South African Sign Language was added later, but that
amendment was **not confirmed** from an official source this session. English
and Afrikaans dominate commercial agriculture; isiZulu, isiXhosa, Sesotho and
Setswana are needed for farm workers and communal farmers (not sourced).

## 9. Connectivity

No reliable country figure found in the GSMA report opened [20] (S).

## Sources

| # | Source | Type | Accessed |
| --- | --- | --- | --- |
| 1 | gov.za, [Animal Identification Act 6 of 2002](https://www.gov.za/documents/animal-identification-act) | P | 2026-12-14 |
| 2 | gov.za, [Register an animal identification mark](https://www.gov.za/services/animal-improvement/register-animal-identification-mark) | P | 2026-12-14 |
| 3 | gov.za, [Gazette 55507, R. 7993, draft animal identification regulations](https://www.gov.za/sites/default/files/gcis_document/202610/55507reg12056gon7993.pdf) | P | 2026-12-14 |
| 4 | gov.za, [Gazette 54757, R. 7524, draft Animal Health Regulations](https://www.gov.za/sites/default/files/gcis_document/202606/54757reg12002gon7524.pdf) | P | 2026-12-14 |
| 5 | CSIR, [LITS SA](https://lits.csir.co.za) | P | 2026-12-14 |
| 6 | Farmer's Weekly, [RMIS unveils Phase 2 of its Traceability Platform](https://www.farmersweekly.co.za/agri-news/south-africa/rmis-unveils-phase-2-of-its-traceability-platform/) (search result only) | S | 2026-12-14 |
| 7 | gov.za, [Register a stock remedy](https://www.gov.za/services/fertilizers-farm-feeds-agricultural-remedies/register-stock-remedy) | P | 2026-12-14 |
| 8 | SAHPRA, [Registration of veterinary medicines: MRLs and withdrawal periods](https://www.sahpra.org.za/wp-content/uploads/2020/01/a0a7ad443.07MRLandwithdrawalperiodsJan04v1.pdf) | P | 2026-12-14 |
| 9 | SAHPRA, [Clean List of Registered Veterinary Products](https://www.sahpra.org.za/wp-content/uploads/2020/11/Clean-List-of-Registered-Veterinary-Products.xlsx.pdf) | P | 2026-12-14 |
| 10 | gov.za, [Renew agricultural remedy registration](https://www.gov.za/services/fertilizers-farm-feeds-agricultural-remedies/renew-agricultural-remedy-registration) (search result only) | P | 2026-12-14 |
| 11 | gov.za, [Board Notice 709 of 2024, Gazette 51903](https://www.gov.za/sites/default/files/gcis_document/202501/51903bn709.pdf) | P | 2026-12-14 |
| 12 | DALRRD, [Guideline for FBO registration](https://old.dalrrd.gov.za/doaDev/sideMenu/Food%20Import%20&%20Export%20Standard/docs/Guideline%20for%20FBO%20registration_%20(002).pdf) (search result only) | P | 2026-12-14 |
| 13 | Law library, [Registration of Deeds Regulations, 1963](https://lawlibrary.org.za/akn/za/act/gn/1963/r474/eng@1998-06-22) (search result only) | P | 2026-12-14 |
| 14 | gov.za, [POPIA, Act 4 of 2013 (PDF)](https://www.gov.za/sites/default/files/gcis_document/201409/3706726-11act4of2013protectionofpersonalinforcorrect.pdf) | P | 2026-12-14 |
| 15 | acts.co.za, [POPIA section 72](https://source.acts.co.za/protection-of-personal-information-act-2013/72__transfers_of_personal_info.php) (search result only) | S | 2026-12-14 |
| 16 | National Bank of Belgium, [ISO 4217 codes, update 17 July 2024](https://nbb.be/doc/dd/onegate/data/iso4217_currency_codes_2024.pdf) | S | 2026-12-14 |
| 17 | SARS, [Tax Invoices](https://www.sars.gov.za/businesses-and-employers/tax-invoices/) | P | 2026-12-14 |
| 18 | SARS, [VAT modernisation consultation paper, August 2026](https://www.sars.gov.za/vat-modernisation-consultation-paper-august-2026/) | P | 2026-12-14 |
| 19 | Wikipedia, [Linguistic rights in African constitutions](https://en.wikipedia.org/wiki/List_of_linguistic_rights_in_African_constitutions) | S | 2026-12-14 |
| 20 | GSMA, [The Mobile Economy Africa 2026](https://www.gsma.com/solutions-and-impact/connectivity-for-good/mobile-economy/wp-content/uploads/2026/06/The-Mobile-Economy-Africa-2026.pdf) | S | 2026-12-14 |
