# 12. Shapefile reprojection and attribute mapping

Size: M. Migration: no (expected). Depends on: none.

## Goal

A Shapefile in a projected coordinate system (for example a UTM zone or a
national grid) imports correctly, and its attribute table can supply field
names and other properties. Today such a file is rejected as "coordinates out
of range", or worse, mis-placed if its numbers happen to look like degrees.

## Context

- `src/Application/Common/Imports/GeospatialImportParser.cs` creates geometry
  with SRID 4326 unconditionally. `ParseShapefile` reads only the `.shp` entry
  from the uploaded archive; the `.prj` and `.dbf` entries are ignored.
- Use cases: `src/Application/GeospatialImport` (create job, preview, apply).
- Tests: `tests/Application.UnitTests/GeospatialImportTests.cs`.
- The parser lives in Application, so any library it uses must not pull in
  ASP.NET or infrastructure dependencies. `ProjNet` is a pure managed library
  that works with NetTopologySuite; confirm its licence and current version
  before adding it. If you judge that the dependency belongs behind a port
  implemented in Infrastructure instead, do that and say why.

## Requirements

1. Read the `.prj` entry when present. Parse its WKT, and transform all
   coordinates to WGS84 (EPSG:4326) before validation.
2. No `.prj`: keep today's behaviour (assume WGS84) but add a preview warning
   `crs_assumed_wgs84` so the user knows.
3. Unparseable or unsupported `.prj`: fail the job with a specific error code;
   never import untransformed coordinates.
4. Record the detected source CRS name on the job so preview can show it.
5. Read the `.dbf` attribute table. Preview returns the column names and sample
   values, and the apply step accepts an optional mapping from attribute columns
   to field name and external reference. Unmapped attributes are ignored.
6. Respect the existing size and feature-count limits when reading the extra
   archive entries, and guard against oversized or malicious entries at least
   as strictly as the `.shp` path does (check what it enforces today).
7. KML, GeoJSON and ISOXML paths are unchanged.

## Tests

- Fixtures built in test code (no binary files downloaded): a UTM polygon with
  `.prj` that lands on known WGS84 coordinates within a small tolerance; a file
  without `.prj`; a corrupt `.prj`; a `.dbf` with names in a non-ASCII code
  page.
- Existing geospatial tests pass unchanged.

## Scope limits

- Vector polygons only, as today. No raster, no datum-grid shift files.
- If a job-table column is needed for requirement 4, this becomes a migration
  task: follow the migration rules in the index.

## Acceptance criteria

- A projected Shapefile round-trips to the correct location in the preview.
- OpenAPI baseline diff limited to the preview and apply shapes you changed.
- Gap audit "Imports" row and `status.json` D019 updated.
