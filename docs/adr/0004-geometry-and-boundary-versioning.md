# 0004. Geometry and boundary versioning with PostGIS

- Status: Proposed (as built)
- Date: 2026-12-14
- Related tasks: [12](../tasks/12-shapefile-crs-attributes.md) adds reprojection
  from a shapefile's `.prj`; [13](../tasks/13-isoxml-task-data.md) adds ISOXML.

## Context

Field boundaries drive area, input rates, yield per hectare, compliance (EUDR
plot evidence) and machinery work. Boundaries change: fields are split, merged
and redrawn. Records made against an old boundary must still make sense later.
The engineering plan asked for `geography` storage with a generated `geometry`
projection and a boundary versioning model.

## Decision

- **Storage type.** Boundaries are PostGIS `geography(MultiPolygon, 4326)`:
  WGS84 longitude and latitude, with distances and areas in metres on the
  spheroid. No generated `geometry` column exists. Code casts with
  `boundary::geometry` where a geometry-only function such as `ST_IsValid`,
  `ST_SRID` or `ST_Equals` is needed.
- **Area is computed by the database.** `area_ha` is a stored generated column,
  `ST_Area(boundary) / 10000`, so the application cannot write an area that
  disagrees with the shape.
- **Versioning.** A field's shape lives in `farm.field_boundary_versions`, one
  row per version with `valid_from` and an optional `valid_to`. An exclusion
  constraint on `(tenant_id, field_id, daterange(valid_from, valid_to))` makes
  overlapping validity periods impossible. Changing a boundary closes the
  current version the day before the new one starts and inserts a new row; old
  rows are never edited.
- **Records pin a version.** Operations, crop zones, crop-plan allocations,
  satellite statistics and EUDR plot evidence store the `BoundaryVersionId`
  they were made against, so history keeps its original geometry. Soil zones
  follow the same pattern with `SoilZoneBoundaryVersion`.
- **Validation on ingest.** The domain constructor rejects empty or invalid
  multipolygons. Imports run through a preview step that flags out-of-range
  coordinates, invalid topology, zero area, too many vertices and overlaps
  before anything is applied. Invalid shapes are rejected, not silently repaired
  with `ST_MakeValid`. Imports currently assume SRID 4326 (task 12).
- **Indexes.** GiST indexes on boundary columns support spatial queries.
- **Domain exception.** `Domain` references NetTopologySuite so aggregates can
  hold `MultiPolygon` values. This is the one geometry exception to the
  no-dependencies rule in [0001](0001-clean-architecture-vertical-slices.md).

## Consequences

- Areas are correct anywhere on Earth without choosing a projection per farm.
- Geometry-only PostGIS functions need a cast, and some are slower on
  `geography`. Add a generated `geometry` column only if profiling shows the
  casts matter.
- History is exact, at the cost of joins through the version table for the
  current shape (`valid_to IS NULL`).
- Map-tile serving (`ST_AsMVT`) from the plan is not built.

## Evidence in code

- `src/Domain/FarmField/FieldBoundaryVersion.cs` - validity window, `Close`, rejection of invalid geometry.
- `src/Infrastructure/Data/Config/FarmField/FieldBoundaryVersionConfiguration.cs` - `geography (multipolygon, 4326)` and the generated `area_ha`.
- `Infrastructure/Platform/Migrations/20260828091902_InitialPlatform.cs` - GiST index and the `ex_field_boundary_versions_validity` exclusion constraint.
- `src/Application/GeospatialImport/Apply/ApplyHandler.cs` - closes the current version and inserts the next.
- `src/Application/Common/Imports/GeospatialImportParser.cs` - ingest validation, SRID 4326.
- `src/Domain/GeospatialImportJob/GeospatialImportStatus.cs` - upload, validate, apply lifecycle.
- `src/Domain/CropZone/CropZone.cs`, `src/Domain/CropPlan/CropPlanAllocation.cs`, `src/Domain/FieldOperationRecord/FieldOperationRecord.cs`, `src/Domain/SatelliteFieldStatistic/SatelliteFieldStatistic.cs`, `src/Domain/EudrDueDiligenceCase/EudrPlotEvidence.cs` - records that pin `BoundaryVersionId`.
- `src/Domain/SoilZone/SoilZoneBoundaryVersion.cs`
- `src/Domain/Domain.csproj` - the NetTopologySuite reference.
- `tests/Application.UnitTests/GeospatialImportTests.cs`
