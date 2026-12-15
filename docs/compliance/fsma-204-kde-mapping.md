# FSMA 204 Key Data Element mapping

Task 23. Written 15 December 2026. This maps every Key Data Element (KDE) of the FDA
Food Traceability Rule that applies to farms and packers onto the MurimiOS record that
supplies it, lists the elements that have no home yet, and records which version of the
rule the `fda-fsma-204-food-traceability-2022` pack was built from.

This is a readiness aid, not legal advice or certification.

## Sources and versions used

| Source | Version or date | Used for |
| --- | --- | --- |
| [Final rule, 21 CFR part 1 subpart S](https://www.federalregister.gov/documents/2022/11/21/2022-24417/requirements-for-additional-traceability-records-for-certain-foods) | 87 FR 70910, published 21 November 2022, effective 20 January 2023 | KDEs per Critical Tracking Event (CTE): 1.1325 harvesting and cooling, 1.1330 initial packing, 1.1340 shipping, 1.1345 receiving, 1.1350 transformation; 1.1315 traceability plan; 1.1320 lot codes; 1.1455 sortable spreadsheet |
| [Compliance date extension](https://www.federalregister.gov/documents/2025/08/07/2025-14967/requirements-for-additional-traceability-records-for-certain-foods-compliance-date-extension) | FR Doc. 2025-14967, 7 August 2025 | Compliance date |
| [FDA rule page](https://www.fda.gov/food/food-safety-modernization-act-fsma/fsma-final-rule-requirements-additional-traceability-records-certain-foods) | Read 14 December 2026 | Current status, templates |
| [FDA sortable spreadsheet template (PDF)](https://www.fda.gov/media/179616/download), [Excel](https://www.fda.gov/media/179617/download) | Undated on the FDA page; read 14 December 2026 | Spreadsheet column names |

### Compliance date

The original compliance date was 20 January 2026. FDA moved it to **20 July 2028** by
final rule (FR Doc. 2025-14967), and Congress also directed FDA not to enforce the rule
before that date. In 2026 FDA held public meetings on lot-level tracking (15 June and
6 November 2026) and published a draft enforcement discretion policy for certain retail
food establishments and restaurants; neither changes the farm and packer KDEs. Parts of
the FDA page still say 20 January 2026; that text is out of date. Recheck before relying
on the date.

## How MurimiOS records each Critical Tracking Event

| CTE | MurimiOS source | Notes |
| --- | --- | --- |
| Harvesting | `HarvestLot` and its `harvesting` trace event (sync command `RecordHarvestLot`) | The recipient and reference document are only required once the lot has left: a delivery of the harvest lot, or a packing transformation that consumed it. |
| Cooling | none | MurimiOS has no cooling event. Kept off-system; the pack checks for cooling records as evidence. |
| Initial packing | `Transformation` trace event whose input is a `HarvestLot`; the output `StorageLot` is the packed lot | The output lot code is the traceability lot code (TLC). |
| Transformation | `Transformation` trace event whose input is a `StorageLot` | One row per input and output pair. |
| Shipping | `DeliveryDispatch` trace event, one row per `DeliveryLine` of a `StorageLot` | Delivery lines of harvest lots are not a shipping CTE (1.1340(c)); they become the harvesting record's recipient. |
| Receiving | `DeliveryReceipt` trace event, one row per `DeliveryLine` of a `StorageLot` | Covers receipt at the delivery destination recorded in MurimiOS. Receipt of product from an outside supplier through EPCIS capture is not mapped (see gaps). |

## Key Data Element to field mapping

"Off-system" means the rule requires the element and MurimiOS has no field for it yet:
the user must keep it elsewhere, and the pack's `FSMA-OFF-09` control asks for evidence
that they do. The evaluators check every element marked "MurimiOS" and report each
missing one by name.

### Locations

| KDE part | MurimiOS field |
| --- | --- |
| Business name of a farm | `Farm.Name` |
| Business name of a packing or transformation site | `Farm.Name` + `SiteInfrastructureAsset.Name` when the transformation names a site (`LocationId`); otherwise the farm |
| Physical location | Geographic coordinates, which the rule accepts in place of a street address: site `Location`, else the centre of the farm's current field boundaries, else the crop zone boundary |
| Country | `Farm.CountryCode` |
| Recipient business name and location | `Delivery.Recipient` and `Delivery.Destination` (free text) |
| Phone number (any location) | **Off-system** |
| City, state, ZIP as separate fields | **Off-system**; coordinates are supplied instead |

### Per CTE

| CTE | KDE (21 CFR) | Spreadsheet column | Source |
| --- | --- | --- | --- |
| Harvesting 1.1325(a) | Commodity and variety | Product Description - Commodity / Variety | `CropZone.Crop`, `CropZone.Variety` |
| | Quantity and unit of measure | Quantity, Unit of Measure | `HarvestLot.EnteredQuantity`, `EnteredUnit` |
| | Farm location description | Farm where the Food was Harvested - ... | Farm (above) |
| | Field or growing area name | Name of the Field or Other Growing Area | `FarmField.Name` |
| | Harvest date | Harvest Date, Event Date | `HarvestLot.HarvestedAt` in the farm's time zone |
| | Immediate subsequent recipient | Immediate Subsequent Recipient - ... | Delivery recipient, or the packing site |
| | Reference document type and number | Reference Document Type / Number | "Delivery note" + `Delivery.DeliveryNumber`, or "Packing record" + the packing event's `TransactionReference` |
| Cooling 1.1325(b) | All | Cooling columns | **Off-system** |
| Initial packing 1.1330(a) | Commodity, variety, quantity and unit of food received | Input Product Description, Input Quantity, Input Unit of Measure | Harvest lot and the input `TraceEventObject` |
| | Farm location, field name, harvest date | Farm and field columns, Harvest Date | From the harvest lot (as above) |
| | Harvester business name and phone | Farm Business Name; phone off-system | The packing farm is the harvester |
| | Cooling location and date | Cooling columns | **Off-system** |
| | Traceability lot code | Traceability Lot Code | `StorageLot.LotCode` |
| | Product description of packed food | Product Name, Commodity, Variety; packaging size and style off-system | `StorageLot.Crop`, `Variety` |
| | Quantity and unit of packed food | Quantity, Unit of Measure | `StorageLot.EnteredQuantity`, `EnteredUnit` |
| | Packing location (TLC source) | Event Location, TLC Source | Packing site (above) |
| | Packing date | Event Date | Transformation `OccurredAt` |
| | Reference document | Reference Document Type / Number | "Packing record" + `TransactionReference` (optional on the API, so it can be missing) |
| Shipping 1.1340(a) | TLC, quantity and unit, product description | as above | `StorageLot`, `DeliveryLine` |
| | Recipient location | Immediate Subsequent Recipient - ... | `Delivery.Recipient`, `Destination` |
| | Ship-from location | Event Location - ... | Shipping farm |
| | Ship date | Event Date | `Delivery.DispatchedAt` |
| | TLC source or TLC source reference | Traceability Lot Code Source - ... | Site of the transformation that produced the lot |
| | Reference document | Reference Document Type / Number (2) | "Delivery note" + `DeliveryNumber`; "Transaction reference" + `TransactionReference` |
| Receiving 1.1345(a) | TLC, quantity and unit, product description | as above | `StorageLot`, `DeliveryLine` |
| | Immediate previous source | Immediate Previous Source - ... | Shipping farm |
| | Receiving location | Event Location - ... | `Delivery.Recipient`, `Destination` |
| | Receive date | Event Date | `Delivery.ReceivedAt` |
| | TLC source, reference document | as shipping | as shipping |
| Transformation 1.1350(a) | Input TLC, product, quantity and unit | Input columns | Input `StorageLot` and `TraceEventObject` |
| | New TLC, product, quantity and unit | TLC, Product, Quantity columns | Output `StorageLot` |
| | Location (TLC source), completion date | Event Location, TLC Source, Event Date | Transformation site, `OccurredAt` |
| | Reference document | Reference Document Type / Number | "Production record" + `TransactionReference` |

## Elements with no home yet

None of these were added in task 23. Each needs new columns, so adding them is a
migration task and is reported here rather than built.

| Gap | Affects | Smallest fix |
| --- | --- | --- |
| Phone numbers for farms, sites, recipients and sources | Every CTE | Contact phone on `Farm`, `SiteInfrastructureAsset` and `Delivery` |
| Structured address (street, city, state, ZIP) | Every CTE | Optional address on `Farm` and `SiteInfrastructureAsset`; coordinates already satisfy the rule |
| Packaging size and packaging style | Product description on packing, shipping, receiving, transformation | Two optional fields on `StorageLot` (and the transformation output request) |
| Brand name | Product description | Optional field on `StorageLot` |
| Cooling events | Cooling CTE and cooling KDEs at initial packing | A cooling event type, or a `cooling` business step on a new trace event slice |
| Recipient as a structured party | Shipping, receiving | Link `Delivery` to a supply-network partner instead of free text |
| Receipt of food from outside suppliers | Receiving | Map EPCIS `receiving` captures (`src/Application/Epcis`) to receiving rows |
| Food Traceability List membership | Scope | A reference list of FTL foods so the export and evaluators only consider covered foods; today the user picks the product |

## Traceability lot codes

The rule (1.1320) requires a TLC to be assigned when food is initially packed,
transformed or first received from a fishing vessel, and not otherwise.

- `StorageLot.LotCode` (unique per tenant, 120 characters) is the TLC. It is assigned by
  `CreateTransformation`, which is exactly initial packing or transformation, and the
  transformation event is the TLC source. This satisfies the rule.
- `HarvestLot.LotCode` is a farm lot reference, not a TLC; the harvesting record uses it
  only to identify the lot. Harvest lots shipped unpacked carry no TLC, as the rule expects.
- Gap: harvest and storage lot codes are unique within their own table, not across both.
  A storage lot whose code equals a harvest lot code is ambiguous in a records request.
  The `fsma204.lot_codes` evaluator reports such codes and any storage lot without an
  assigning event. A cross-table constraint would need a migration.

## Pack and evaluators

`fda-fsma-204-food-traceability-2022` (code `FDA-FSMA-204`, jurisdiction US):

| Control | Evaluator | Applicability |
| --- | --- | --- |
| FSMA-PLAN-01 Traceability plan (1.1315) | `evidence.minimum`, 1 document within 365 days | Mandatory, critical |
| FSMA-HAR-02 Harvesting KDEs | `fsma204.harvesting.kdes` | Conditional, critical |
| FSMA-COOL-03 Cooling KDEs | `evidence.minimum` | Conditional |
| FSMA-PACK-04 Initial packing KDEs | `fsma204.initial_packing.kdes` | Conditional, critical |
| FSMA-SHIP-05 Shipping KDEs | `fsma204.shipping.kdes` | Conditional, critical |
| FSMA-RECV-06 Receiving KDEs | `fsma204.receiving.kdes` | Conditional, critical |
| FSMA-TRAN-07 Transformation KDEs | `fsma204.transformation.kdes` | Conditional, critical |
| FSMA-TLC-08 Lot codes | `fsma204.lot_codes` | Conditional, critical |
| FSMA-OFF-09 Off-system KDEs | `evidence.minimum` | Mandatory |

The CTE evaluators return NotApplicable when the farm has no events of that type, so
the controls are Conditional and do not block submission. A NonConformant result scores
the share of complete records, and its notes name each incomplete lot and its missing
elements; completing the assessment turns that into a finding through the existing
findings and corrective-action workflow. An assessment can limit the window with
`{"fsma204From": "yyyy-MM-dd", "fsma204To": "yyyy-MM-dd"}` in its scope.

## Sortable spreadsheet export

`GET /api/v1/traceability/fsma-204/sortable-spreadsheet?product=&from=&to=&farmId=`
(permission `traceability.read`) returns a UTF-8 CSV for one product (commodity or
product name, case-insensitive) and an inclusive date range of at most 731 days (records
are kept for two years). Each export writes an `Exported` audit event for
`Fsma204SortableSpreadsheet` with the product, range, row count and SHA-256 of the file,
and a `Traceability.Fsma204SpreadsheetExported` outbox message.

The FDA template has one tab per CTE. MurimiOS writes one sheet with a
`Critical Tracking Event` column, because FDA asks for an electronic sortable
spreadsheet containing the KDEs and does not require its template. Column names follow
the template; its event-specific location and date columns ("Location Description for
the Location from which you Shipped the Food", "Shipping Date", "Date you Received the
Food", and so on) are the shared `Event Location - ...` and `Event Date` columns, read
together with the `Critical Tracking Event` value. Rows are sorted by event date, lot
code and event. Cells that would start a spreadsheet formula are prefixed with `'`.

## USDA Harmonized GAP

The checklist fits the existing control types, so a second pack
`usda-harmonized-gap-v3-1` covers the General Questions (G) and Field Operations and
Harvesting (F) scopes of Harmonized GAP Standard 3.1 / Combined Checklist 6.2 (effective
3 July 2025, [USDA AMS](https://www.ams.usda.gov/services/auditing/gap-ghp/harmonized)).
Written policies, plans and records map to `evidence.minimum`; traceability, chemical
use, field identification, operations and corrective actions reuse the existing
evaluators. Post-harvest, warehouse, logo-use, food defense and tomato scopes are not
mapped; they are document checks that a tenant can add with the existing endpoints.
