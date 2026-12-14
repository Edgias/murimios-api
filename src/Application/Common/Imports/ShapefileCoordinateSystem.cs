using System.Text;
using NetTopologySuite.Geometries;
using ProjNet.CoordinateSystems;
using ProjNet.CoordinateSystems.Transformations;

namespace EdgIQ.MurimiOS.Application.Common.Imports;

/// <summary>
/// Reads the WKT in a Shapefile <c>.prj</c> entry and transforms coordinates from it to WGS84 longitude and
/// latitude (EPSG:4326). This is the only type that references ProjNet, so the library can be replaced here alone.
/// </summary>
internal sealed class ShapefileCoordinateSystem
{
    public const int MaximumPrjBytes = 65_536;
    private const double Wgs84SemiMajorAxis = 6_378_137d;
    private const double Wgs84InverseFlattening = 298.257223563;
    private const double Grs80InverseFlattening = 298.257222101;

    private readonly MathTransform transform;

    private ShapefileCoordinateSystem(string name, MathTransform transform, bool datumShiftMissing)
    {
        Name = name;
        this.transform = transform;
        DatumShiftMissing = datumShiftMissing;
    }

    /// <summary>The coordinate system name declared in the .prj, for example <c>WGS_1984_UTM_Zone_35S</c>.</summary>
    public string Name { get; }

    /// <summary>
    /// True when the source datum is not on a WGS84-compatible ellipsoid and the WKT gives no TOWGS84 parameters,
    /// so no datum shift could be applied. Positions can then be off by up to a few hundred metres.
    /// </summary>
    public bool DatumShiftMissing { get; }

    public static ShapefileCoordinateSystem Parse(byte[] prj)
    {
        string wkt = DecodeWkt(prj);
        CoordinateSystem source;
        try
        {
            source = new CoordinateSystemFactory().CreateFromWkt(wkt);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new GeospatialParseException("invalid_prj", "The .prj file could not be read as a coordinate system definition.");
        }
        if (source is null)
            throw new GeospatialParseException("invalid_prj", "The .prj file could not be read as a coordinate system definition.");

        string name = string.IsNullOrWhiteSpace(source.Name) ? "Unnamed coordinate system" : source.Name.Trim();
        if (name.Length > 200) name = name[..200];
        HorizontalDatum? datum = source switch
        {
            ProjectedCoordinateSystem projected => projected.GeographicCoordinateSystem?.HorizontalDatum,
            GeographicCoordinateSystem geographic => geographic.HorizontalDatum,
            _ => throw new GeospatialParseException("unsupported_crs",
                $"The coordinate system '{name}' is not supported. Use a projected or geographic coordinate system.")
        };
        if (datum?.Ellipsoid is null)
            throw new GeospatialParseException("invalid_prj", "The .prj coordinate system has no datum or ellipsoid.");

        MathTransform mathTransform;
        try
        {
            mathTransform = new CoordinateTransformationFactory()
                .CreateFromCoordinateSystems(source, GeographicCoordinateSystem.WGS84).MathTransform;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new GeospatialParseException("unsupported_crs",
                $"The coordinate system '{name}' is not supported for reprojection to WGS84.");
        }

        bool shiftMissing = !IsWgs84CompatibleEllipsoid(datum.Ellipsoid)
            && (datum.Wgs84Parameters is null || datum.Wgs84Parameters.HasZeroValuesOnly);
        return new ShapefileCoordinateSystem(name, mathTransform, shiftMissing);
    }

    public Coordinate ToWgs84(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw new GeospatialParseException("crs_transform_failed", "A shapefile coordinate is not a finite number.");
        double longitude = x;
        double latitude = y;
        try
        {
            transform.Transform(ref longitude, ref latitude);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new GeospatialParseException("crs_transform_failed",
                $"A coordinate could not be transformed from '{Name}' to WGS84.");
        }
        if (!double.IsFinite(longitude) || !double.IsFinite(latitude))
            throw new GeospatialParseException("crs_transform_failed",
                $"A coordinate could not be transformed from '{Name}' to WGS84.");
        return new Coordinate(longitude, latitude);
    }

    private static string DecodeWkt(byte[] prj)
    {
        string wkt;
        try
        {
            wkt = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(prj);
        }
        catch (DecoderFallbackException)
        {
            throw new GeospatialParseException("invalid_prj", "The .prj file is not valid text.");
        }
        wkt = wkt.TrimStart('﻿').Trim();
        if (wkt.Length == 0) throw new GeospatialParseException("invalid_prj", "The .prj file is empty.");
        return wkt;
    }

    private static bool IsWgs84CompatibleEllipsoid(Ellipsoid ellipsoid)
    {
        double semiMajorMetres = ellipsoid.SemiMajorAxis * (ellipsoid.AxisUnit?.MetersPerUnit ?? 1d);
        if (Math.Abs(semiMajorMetres - Wgs84SemiMajorAxis) > 0.5) return false;
        double inverseFlattening = ellipsoid.InverseFlattening;
        return Math.Abs(inverseFlattening - Wgs84InverseFlattening) < 1e-6
            || Math.Abs(inverseFlattening - Grs80InverseFlattening) < 1e-6;
    }
}
