using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using NetTopologySuite;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.Common.Imports;

public sealed record GeospatialParseResult(
    IReadOnlyList<ParsedGeospatialFeature> Features,
    IReadOnlyList<GeospatialValidationIssue> FileIssues)
{
    /// <summary>Name of the coordinate system the source declared, or null when none was declared.</summary>
    public string? SourceCrs { get; init; }

    /// <summary>Warnings about the whole file. Unlike <see cref="FileIssues"/>, they do not fail the import.</summary>
    public IReadOnlyList<GeospatialValidationIssue> FileWarnings { get; init; } = [];
}
