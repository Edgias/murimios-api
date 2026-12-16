# Practice-based analytics

Added by task 10 (December 2026). Users compare crop-zone outcomes (yield, cost,
margin, operations completion) by management practice, alongside the existing
crop and variety comparison. There is no statistical modelling or significance
testing, and no cross-tenant (benchmark) practice comparison.

## Practice taxonomy

A practice is a code within a category. The shared starter set is defined in
code (`src/Domain/ManagementPractice/PracticeTaxonomy.cs`) and versioned as
`murimios-practices-v1`. Change it only by publishing a new version, because
projection runs record the version they captured.

| Category | Codes |
| --- | --- |
| `tillage` | `conventional`, `reduced`, `strip_till`, `no_till` |
| `irrigation` | `rainfed`, `centre_pivot`, `sprinkler`, `drip`, `furrow`, `flood` |
| `establishment` | `direct_drilled`, `precision_planted`, `broadcast`, `transplanted` |
| `crop_protection` | `calendar_spray`, `integrated_pest_management`, `biological`, `organic` |

Tenants add their own codes with `POST /api/v1/analytics/practices`
(`analytics.manage`), in a starter category or a new one such as
`planting_window` or `input_programme`. Codes are lower-case letters, digits and
underscores. A tenant cannot redefine a starter code, and `unspecified` is
reserved. `GET /api/v1/analytics/practices?category=` lists both sets.

## Tagging crop zones

A crop zone belongs to one season, so tagging the crop zone tags the season.
Each crop zone has at most one practice per category, so comparison groups never
overlap.

- `GET /api/v1/crop-zones/{cropZoneId}/practices` (`production.read`) returns
  the tags and, separately, suggestions derived from recorded operations.
- `PUT /api/v1/crop-zones/{cropZoneId}/practices/{category}` (`production.write`)
  with `{ "practiceCode": "no_till", "notes": null, "acceptSuggestion": false }`
  sets or replaces the tag. With `acceptSuggestion: true` the request is
  rejected unless the current suggestion for that category is exactly that code;
  the tag then records its source as `AcceptedSuggestion`.
- `DELETE /api/v1/crop-zones/{cropZoneId}/practices/{category}` removes it.

Every change writes an audit event and an outbox message
(`Production.CropZonePracticeTagged` or `...Untagged`). Nothing is ever tagged
automatically.

### Derivation mapping

Suggestions come from the crop zone's field operations that are not superseded
(`OperationType`) and its completed or verified work orders (`WorkType`). Text is
lower-cased, every run of other characters becomes one space, and phrases match
whole words. Within a category the first matching rule wins for each operation,
in the order below. If a category's operations point to more than one code, the
suggestion is ambiguous and nothing is suggested. Practices that leave no trace
in operations, such as `rainfed`, are never suggested.

| Category | Code | Phrases |
| --- | --- | --- |
| tillage | `no_till` | no till, notill, zero till, direct drill, direct drilling |
| tillage | `strip_till` | strip till, strip tillage |
| tillage | `reduced` | minimum till(age), min till, reduced till(age), conservation tillage |
| tillage | `conventional` | plough(ing), plow(ing), mouldboard, moldboard, disc harrow, disking, discing |
| irrigation | `centre_pivot` | centre pivot, center pivot, pivot irrigation |
| irrigation | `drip` | drip, drip irrigation, trickle irrigation |
| irrigation | `sprinkler` | sprinkler, sprinkler irrigation, overhead irrigation |
| irrigation | `furrow` | furrow irrigation |
| irrigation | `flood` | flood irrigation, basin irrigation |
| establishment | `transplanted` | transplant, transplanting, transplanted |
| establishment | `precision_planted` | precision planting, precision planter, precision planted |
| establishment | `direct_drilled` | direct drill, direct drilling, seed drill, drilling |
| establishment | `broadcast` | broadcast seeding, broadcast sowing, broadcasting seed |
| crop_protection | `biological` | biological control, biocontrol, beneficial insects, biopesticide |
| crop_protection | `integrated_pest_management` | ipm, integrated pest management |
| crop_protection | `organic` | organic spray, organic programme, organic program |
| crop_protection | `calendar_spray` | calendar spray, scheduled spray, preventive spray programme |

The table is `PracticeDerivation.Rules`; keep the two in step.

## Practice as a projection dimension

When a projection run succeeds, the Worker also writes one
`analytics.practice_dimensions` row per crop zone and tagged category, and sets
`projection_runs.practice_taxonomy_version`. The rows are append-only, so a
later retag never changes what an earlier run reported. Existing facts and
dimension snapshots are untouched: runs from before this change have no
taxonomy version and are left out of practice comparisons (the response counts
their facts). Re-project a period to include it; the new revision supersedes the
old run as usual.

## Comparison

`GET /api/v1/analytics/comparisons/practices` (`analytics.read`) takes
`metricCode`, `category`, `from`, `to`, and optional `farmId`, `crop` and
`minimumCropZones`. It uses current crop-zone facts (any fact kind with a crop
zone) and applies organisation scope exactly as the crop comparison does: an
out-of-scope `farmId` is not found, and without `farmId` a restricted user sees
only their farms.

The response has `metricCode`, `category`, `minimumCropZones`,
`excludedFactsWithoutPracticeDimension` and `groups`. Each group is one practice
code (or `unspecified` for crop zones with no practice in that category), unit
and value kind, with distinct crop-zone count, observations, average, minimum,
maximum and average data quality. Groups with fewer crop zones than the minimum
are returned with `lowSample: true` and sorted after the others, never hidden.
The default minimum is 5, set by `Analytics:PracticeComparison:MinimumCropZones`;
`minimumCropZones` overrides it per request.
