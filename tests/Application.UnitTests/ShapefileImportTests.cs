using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Imports;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.UnitTests;
using GeospatialImportFormat = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportFormat;

/// <summary>
/// Shapefile .prj reprojection and .dbf attributes. Fixtures are built in code. The expected WGS84 positions were
/// computed independently with PROJ (pyproj 3.7, EPSG:32736 and EPSG:2154 to EPSG:4326).
/// </summary>
public sealed class ShapefileImportTests
{
    private const double Tolerance = 1e-6; // about 0.1 m

    private const string Utm36SouthWkt = """PROJCS["WGS_1984_UTM_Zone_36S",GEOGCS["GCS_WGS_1984",DATUM["D_WGS_1984",SPHEROID["WGS_1984",6378137.0,298.257223563]],PRIMEM["Greenwich",0.0],UNIT["Degree",0.0174532925199433]],PROJECTION["Transverse_Mercator"],PARAMETER["False_Easting",500000.0],PARAMETER["False_Northing",10000000.0],PARAMETER["Central_Meridian",33.0],PARAMETER["Scale_Factor",0.9996],PARAMETER["Latitude_Of_Origin",0.0],UNIT["Meter",1.0]]""";

    private const string Lambert93Wkt = """PROJCS["RGF_1993_Lambert_93",GEOGCS["GCS_RGF_1993",DATUM["D_RGF_1993",SPHEROID["GRS_1980",6378137.0,298.257222101]],PRIMEM["Greenwich",0.0],UNIT["Degree",0.0174532925199433]],PROJECTION["Lambert_Conformal_Conic"],PARAMETER["False_Easting",700000.0],PARAMETER["False_Northing",6600000.0],PARAMETER["Central_Meridian",3.0],PARAMETER["Standard_Parallel_1",49.0],PARAMETER["Standard_Parallel_2",44.0],PARAMETER["Latitude_Of_Origin",46.5],UNIT["Meter",1.0]]""";

    private const string Arc1950Utm35SouthWkt = """PROJCS["Arc_1950_UTM_Zone_35S",GEOGCS["GCS_Arc_1950",DATUM["D_Arc_1950",SPHEROID["Clarke_1880_Arc",6378249.145,293.466307656]],PRIMEM["Greenwich",0.0],UNIT["Degree",0.0174532925199433]],PROJECTION["Transverse_Mercator"],PARAMETER["False_Easting",500000.0],PARAMETER["False_Northing",10000000.0],PARAMETER["Central_Meridian",27.0],PARAMETER["Scale_Factor",0.9996],PARAMETER["Latitude_Of_Origin",0.0],UNIT["Meter",1.0]]""";

    private static readonly (double X, double Y)[] UtmSquare =
        [(290000, 8027000), (290000, 8027500), (290500, 8027500), (290500, 8027000)];

    private readonly GeospatialImportParser parser = new();

    [Fact]
    public void Utm_shapefile_with_prj_lands_on_known_wgs84_coordinates()
    {
        byte[] archive = Zip(("fields.shp", BuildShp(UtmSquare)), ("fields.prj", Encoding.ASCII.GetBytes(Utm36SouthWkt)));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.FileIssues);
        Assert.Empty(result.FileWarnings);
        Assert.Equal("WGS_1984_UTM_Zone_36S", result.SourceCrs);
        ParsedGeospatialFeature feature = Assert.Single(result.Features);
        Assert.True(feature.IsEligible, string.Join(", ", feature.Issues.Select(issue => issue.Code)));
        AssertNear(feature.Boundary, 290000, 8027000, 31.018459478, -17.834609228);
        AssertNear(feature.Boundary, 290500, 8027000, 31.023175371, -17.834657032);
        AssertNear(feature.Boundary, 290500, 8027500, 31.023225217, -17.830140339);
        AssertNear(feature.Boundary, 290000, 8027500, 31.018509442, -17.830092548);
        Assert.Equal(4326, feature.Boundary.SRID);
    }

    [Fact]
    public void Lambert_conformal_conic_shapefile_lands_on_known_wgs84_coordinates()
    {
        (double X, double Y)[] square = [(652000, 6862000), (652000, 6862400), (652400, 6862400), (652400, 6862000)];
        byte[] archive = Zip(("parcels/paris.shp", BuildShp(square)), ("parcels/paris.prj", Encoding.ASCII.GetBytes(Lambert93Wkt)));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.FileIssues);
        Assert.Empty(result.FileWarnings);
        ParsedGeospatialFeature feature = Assert.Single(result.Features);
        Assert.True(feature.IsEligible);
        Coordinate[] ring = ((Polygon)feature.Boundary.GetGeometryN(0)).ExteriorRing.Coordinates;
        Assert.Contains(ring, value => Near(value, 2.345811959, 48.856248141));
        Assert.Contains(ring, value => Near(value, 2.351218488, 48.859874977));
    }

    [Fact]
    public void Projected_shapefile_without_prj_is_not_silently_imported()
    {
        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, Zip(("fields.shp", BuildShp(UtmSquare))));

        Assert.Contains(result.FileWarnings, issue => issue.Code == "crs_assumed_wgs84");
        Assert.Null(result.SourceCrs);
        Assert.All(result.Features, feature => Assert.Contains(feature.Issues, issue => issue.Code == "coordinate_out_of_range"));
    }

    [Fact]
    public void Shapefile_without_prj_assumes_wgs84_and_warns()
    {
        (double X, double Y)[] degrees = [(31, -18), (31, -17.99), (31.01, -17.99), (31.01, -18)];

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, Zip(("fields.shp", BuildShp(degrees))));

        Assert.Empty(result.FileIssues);
        GeospatialValidationIssue warning = Assert.Single(result.FileWarnings);
        Assert.Equal("crs_assumed_wgs84", warning.Code);
        Assert.Equal("warning", warning.Severity);
        Assert.True(Assert.Single(result.Features).IsEligible);
    }

    [Theory]
    [InlineData("this is not a coordinate system")]
    [InlineData("PROJCS[\"Broken\",GEOGCS[")]
    [InlineData("")]
    public void Corrupt_prj_fails_the_import(string prj)
    {
        byte[] archive = Zip(("fields.shp", BuildShp(UtmSquare)), ("fields.prj", Encoding.ASCII.GetBytes(prj)));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.Features);
        Assert.Equal("invalid_prj", Assert.Single(result.FileIssues).Code);
    }

    [Fact]
    public void Unsupported_projection_fails_the_import()
    {
        string wkt = Utm36SouthWkt.Replace("Transverse_Mercator", "Imaginary_Projection");
        byte[] archive = Zip(("fields.shp", BuildShp(UtmSquare)), ("fields.prj", Encoding.ASCII.GetBytes(wkt)));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.Features);
        Assert.Equal("unsupported_crs", Assert.Single(result.FileIssues).Code);
    }

    [Fact]
    public void Datum_without_wgs84_shift_imports_with_a_warning()
    {
        (double X, double Y)[] square = [(300000, 8030000), (300000, 8030500), (300500, 8030500), (300500, 8030000)];
        byte[] archive = Zip(("arc.shp", BuildShp(square)), ("arc.prj", Encoding.ASCII.GetBytes(Arc1950Utm35SouthWkt)));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.FileIssues);
        Assert.Equal("Arc_1950_UTM_Zone_35S", result.SourceCrs);
        Assert.Contains(result.FileWarnings, issue => issue.Code == "datum_shift_not_applied");
        ParsedGeospatialFeature feature = Assert.Single(result.Features);
        Assert.True(feature.IsEligible);
        Coordinate first = feature.Boundary.Coordinates[0];
        Assert.InRange(first.X, 25.0, 25.2);
        Assert.InRange(first.Y, -17.9, -17.7);
    }

    [Fact]
    public void Oversized_prj_entry_is_rejected()
    {
        byte[] prj = Encoding.ASCII.GetBytes(Utm36SouthWkt + new string(' ', 70_000));
        byte[] archive = Zip(("fields.shp", BuildShp(UtmSquare)), ("fields.prj", prj));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Equal("archive_entry_too_large", Assert.Single(result.FileIssues).Code);
    }

    [Fact]
    public void Dbf_attributes_in_declared_code_page_become_feature_properties_and_names()
    {
        (double X, double Y)[] west = [(31, -18), (31, -17.99), (31.01, -17.99), (31.01, -18)];
        (double X, double Y)[] east = [(31.02, -18), (31.02, -17.99), (31.03, -17.99), (31.03, -18)];
        Encoding cyrillic = CodePagesEncodingProvider.Instance.GetEncoding(1251)!;
        byte[] dbf = BuildDbf(0xC9, cyrillic,
            [("NAME", 'C', 30, 0), ("FIELD_ID", 'C', 12, 0), ("AREA_HA", 'N', 10, 2), ("PLANTED", 'D', 8, 0)],
            [["Поле Север", "ZW-001", "12.50", "20261001"], ["Поле Юг", "ZW-002", "", ""]]);
        byte[] archive = Zip(("farm.shp", BuildShp(west, east)), ("farm.dbf", dbf));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.FileIssues);
        Assert.Equal(["Поле Север", "Поле Юг"], result.Features.Select(feature => feature.Name));
        using JsonDocument first = JsonDocument.Parse(result.Features[0].PropertiesJson);
        Assert.Equal("ZW-001", first.RootElement.GetProperty("FIELD_ID").GetString());
        Assert.Equal(12.5, first.RootElement.GetProperty("AREA_HA").GetDouble());
        Assert.Equal("2026-10-01", first.RootElement.GetProperty("PLANTED").GetString());
        using JsonDocument second = JsonDocument.Parse(result.Features[1].PropertiesJson);
        Assert.Equal(JsonValueKind.Null, second.RootElement.GetProperty("AREA_HA").ValueKind);
        Assert.Equal(["NAME", "FIELD_ID", "AREA_HA", "PLANTED"], first.RootElement.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void Cpg_entry_overrides_the_dbf_language_driver()
    {
        (double X, double Y)[] square = [(31, -18), (31, -17.99), (31.01, -17.99), (31.01, -18)];
        Encoding western = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        byte[] dbf = BuildDbf(0x00, western, [("NAME", 'C', 20, 0)], [["Champ Été"]]);
        byte[] archive = Zip(("farm.shp", BuildShp(square)), ("farm.dbf", dbf), ("farm.cpg", Encoding.ASCII.GetBytes("1252")));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Empty(result.FileIssues);
        Assert.Equal("Champ Été", Assert.Single(result.Features).Name);
    }

    [Fact]
    public void Utf8_dbf_without_code_page_is_decoded()
    {
        (double X, double Y)[] square = [(31, -18), (31, -17.99), (31.01, -17.99), (31.01, -18)];
        byte[] dbf = BuildDbf(0x00, new UTF8Encoding(false), [("NAME", 'C', 30, 0)], [["Ñandú Paddock"]]);
        byte[] archive = Zip(("farm.shp", BuildShp(square)), ("farm.dbf", dbf));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Equal("Ñandú Paddock", Assert.Single(result.Features).Name);
    }

    [Fact]
    public void Dbf_with_a_different_record_count_fails_the_import()
    {
        (double X, double Y)[] square = [(31, -18), (31, -17.99), (31.01, -17.99), (31.01, -18)];
        byte[] dbf = BuildDbf(0x57, Encoding.ASCII, [("NAME", 'C', 10, 0)], [["One"], ["Two"]]);
        byte[] archive = Zip(("farm.shp", BuildShp(square)), ("farm.dbf", dbf));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Equal("dbf_record_mismatch", Assert.Single(result.FileIssues).Code);
    }

    [Fact]
    public void Truncated_dbf_fails_the_import()
    {
        (double X, double Y)[] square = [(31, -18), (31, -17.99), (31.01, -17.99), (31.01, -18)];
        byte[] dbf = BuildDbf(0x57, Encoding.ASCII, [("NAME", 'C', 10, 0)], [["One"]]);
        byte[] archive = Zip(("farm.shp", BuildShp(square)), ("farm.dbf", dbf[..^8]));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Equal("invalid_dbf", Assert.Single(result.FileIssues).Code);
    }

    [Fact]
    public void Sidecar_files_must_share_the_shp_base_name()
    {
        byte[] archive = Zip(("fields.shp", BuildShp(UtmSquare)), ("other.prj", Encoding.ASCII.GetBytes(Utm36SouthWkt)));

        GeospatialParseResult result = parser.Parse(GeospatialImportFormat.Shapefile, archive);

        Assert.Contains(result.FileWarnings, issue => issue.Code == "crs_assumed_wgs84");
    }

    private static void AssertNear(MultiPolygon boundary, double sourceX, double sourceY, double longitude, double latitude) =>
        Assert.True(boundary.Coordinates.Any(value => Near(value, longitude, latitude)),
            $"No vertex near ({longitude}, {latitude}) for source ({sourceX}, {sourceY}). Got: "
            + string.Join("; ", boundary.Coordinates.Select(value => $"{value.X:F9},{value.Y:F9}")));

    private static bool Near(Coordinate value, double longitude, double latitude) =>
        Math.Abs(value.X - longitude) < Tolerance && Math.Abs(value.Y - latitude) < Tolerance;

    private static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach ((string name, byte[] content) in entries)
            {
                using Stream stream = archive.CreateEntry(name).Open();
                stream.Write(content);
            }
        return output.ToArray();
    }

    /// <summary>Polygon Shapefile with one single-ring record per ring. Rings are given clockwise and unclosed.</summary>
    private static byte[] BuildShp(params (double X, double Y)[][] rings)
    {
        var records = new List<byte[]>();
        foreach ((double X, double Y)[] open in rings)
        {
            (double X, double Y)[] ring = [.. open, open[0]];
            byte[] content = new byte[44 + 4 + ring.Length * 16];
            BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(0, 4), 5);
            WriteBox(content.AsSpan(4, 32), ring);
            BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(36, 4), 1);
            BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(40, 4), ring.Length);
            BinaryPrimitives.WriteInt32LittleEndian(content.AsSpan(44, 4), 0);
            for (int index = 0; index < ring.Length; index++)
            {
                WriteDouble(content.AsSpan(48 + index * 16, 8), ring[index].X);
                WriteDouble(content.AsSpan(56 + index * 16, 8), ring[index].Y);
            }
            records.Add(content);
        }
        byte[] bytes = new byte[100 + records.Sum(record => 8 + record.Length)];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(0, 4), 9994);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(24, 4), bytes.Length / 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28, 4), 1000);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32, 4), 5);
        WriteBox(bytes.AsSpan(36, 32), rings.SelectMany(ring => ring).ToArray());
        int offset = 100;
        for (int index = 0; index < records.Count; index++)
        {
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset, 4), index + 1);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset + 4, 4), records[index].Length / 2);
            records[index].CopyTo(bytes, offset + 8);
            offset += 8 + records[index].Length;
        }
        return bytes;
    }

    private static byte[] BuildDbf(byte languageDriver, Encoding encoding,
        (string Name, char Type, int Length, int Decimals)[] fields, string[][] rows)
    {
        int headerLength = 32 + fields.Length * 32 + 1;
        int recordLength = 1 + fields.Sum(field => field.Length);
        byte[] bytes = new byte[headerLength + rows.Length * recordLength + 1];
        bytes[0] = 0x03;
        bytes[1] = 126; bytes[2] = 12; bytes[3] = 14;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), rows.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8, 2), (ushort)headerLength);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10, 2), (ushort)recordLength);
        bytes[29] = languageDriver;
        for (int index = 0; index < fields.Length; index++)
        {
            Span<byte> descriptor = bytes.AsSpan(32 + index * 32, 32);
            Encoding.ASCII.GetBytes(fields[index].Name).CopyTo(descriptor);
            descriptor[11] = (byte)fields[index].Type;
            descriptor[16] = (byte)fields[index].Length;
            descriptor[17] = (byte)fields[index].Decimals;
        }
        bytes[headerLength - 1] = 0x0D;
        for (int row = 0; row < rows.Length; row++)
        {
            int offset = headerLength + row * recordLength;
            bytes[offset++] = (byte)' ';
            for (int column = 0; column < fields.Length; column++)
            {
                byte[] value = encoding.GetBytes(rows[row][column]);
                Span<byte> target = bytes.AsSpan(offset, fields[column].Length);
                target.Fill((byte)' ');
                if (fields[column].Type == 'N') value.CopyTo(target[(target.Length - value.Length)..]);
                else value.CopyTo(target);
                offset += fields[column].Length;
            }
        }
        bytes[^1] = 0x1A;
        return bytes;
    }

    private static void WriteBox(Span<byte> target, (double X, double Y)[] points)
    {
        WriteDouble(target[..8], points.Min(point => point.X));
        WriteDouble(target.Slice(8, 8), points.Min(point => point.Y));
        WriteDouble(target.Slice(16, 8), points.Max(point => point.X));
        WriteDouble(target.Slice(24, 8), points.Max(point => point.Y));
    }

    private static void WriteDouble(Span<byte> target, double value) =>
        BinaryPrimitives.WriteInt64LittleEndian(target, BitConverter.DoubleToInt64Bits(value));
}
