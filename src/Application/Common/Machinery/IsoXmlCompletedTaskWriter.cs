using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EdgIQ.MurimiOS.Application.Common.Machinery;

/// <summary>A completed operation reported by a machinery provider, ready to be written as ISOXML.</summary>
public sealed record IsoXmlCompletedTaskRequest(
    string SoftwareVersion,
    string Provider,
    string OperationType,
    string ExternalFieldId,
    string FieldName,
    Guid? LocalFieldId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    decimal? AreaHectares,
    IReadOnlyList<IsoXmlCompletedProduct> Products);

/// <summary>An applied product with canonical totals (L, kg or each) and an optional per-hectare rate in the same unit.</summary>
public sealed record IsoXmlCompletedProduct(string Name, decimal? Total, decimal? RatePerHectare, string? Unit);

/// <summary>
/// Writes a provider-reported, already carried-out operation as an ISO 11783-10 TASKDATA archive so it is staged and
/// reviewed exactly like an imported task file (task 13): one partfield referencing the provider field, one task
/// with status 4 (completed), an effective time record (TIM type 4) whose data log values carry the worked area and
/// each product's applied total on its own device element, and the average rates as the default treatment zone.
/// ISOXML totals have whole-unit resolution (1 L, 1 kg, 1 seed), so totals are rounded to the nearest unit.
/// </summary>
public static class IsoXmlCompletedTaskWriter
{
    /// <summary>Mapping versions starting with this prefix mark provider-generated task files.</summary>
    public const string MappingVersionPrefix = "provider:";
    public const string TaskId = "TSK1";

    public static string MappingVersion(string provider) => $"{MappingVersionPrefix}{provider}:isoxml-v4-1";

    public static byte[] Write(IsoXmlCompletedTaskRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var root = new XElement("ISO11783_TaskData",
            new XAttribute("VersionMajor", "4"),
            new XAttribute("VersionMinor", "3"),
            new XAttribute("ManagementSoftwareManufacturer", Text(request.Provider, 32)),
            new XAttribute("ManagementSoftwareVersion", Text(request.SoftwareVersion, 32)),
            new XAttribute("DataTransferOrigin", "2"));
        if (request.LocalFieldId is not null)
            root.Add(new XElement("AFE", new XAttribute("A", "LINKLIST.XML"), new XAttribute("B", "2"),
                new XAttribute("C", "MurimiOS"), new XAttribute("D", "1"), new XAttribute("E", "1")));

        var partfield = new XElement("PFD", new XAttribute("A", "PFD1"), new XAttribute("B", Text(request.ExternalFieldId, 32)),
            new XAttribute("C", Text(request.FieldName, 32)));
        if (request.AreaHectares is { } fieldArea && fieldArea > 0)
            partfield.Add(new XAttribute("D", SquareMetres(fieldArea).ToString(CultureInfo.InvariantCulture)));
        var products = request.Products.Select((product, index) => (Id: $"PDT{index + 1}", Element: $"DET{index + 1}", Product: product)).ToArray();
        foreach (var item in products) root.Add(new XElement("PDT", new XAttribute("A", item.Id), new XAttribute("B", Text(item.Product.Name, 32))));
        root.Add(partfield);

        string designator = $"{request.OperationType} {request.StartedAt.UtcDateTime:yyyy-MM-dd}";
        var task = new XElement("TSK", new XAttribute("A", TaskId), new XAttribute("B", Text(designator, 32)),
            new XAttribute("E", "PFD1"), new XAttribute("G", "4"));
        var zone = new XElement("TZN", new XAttribute("A", "1"), new XAttribute("B", "Average rate"));
        foreach (var item in products)
            if (item.Product.RatePerHectare is { } rate && item.Product.Unit is { } unit && IsoXmlDdi.EncodeRate(rate, unit) is { } encoded)
                zone.Add(new XElement("PDV", new XAttribute("A", IsoXmlDdi.Format(encoded.Ddi)),
                    new XAttribute("B", encoded.Value.ToString(CultureInfo.InvariantCulture)), new XAttribute("C", item.Id)));
        if (zone.HasElements) { task.Add(new XAttribute("H", "1")); task.Add(zone); }
        foreach (var item in products) task.Add(new XElement("PAN", new XAttribute("A", item.Id), new XAttribute("E", item.Element)));

        var time = new XElement("TIM", new XAttribute("A", Timestamp(request.StartedAt)));
        if (request.EndedAt is { } ended && ended >= request.StartedAt) time.Add(new XAttribute("B", Timestamp(ended)));
        time.Add(new XAttribute("D", "4"));
        if (request.AreaHectares is { } area && area > 0)
            time.Add(new XElement("DLV", new XAttribute("A", IsoXmlDdi.Format(IsoXmlDdi.TotalArea)),
                new XAttribute("B", SquareMetres(area).ToString(CultureInfo.InvariantCulture))));
        foreach (var item in products)
            if (item.Product.Total is { } total && TotalDdi(item.Product.Unit) is { } ddi)
                time.Add(new XElement("DLV", new XAttribute("A", IsoXmlDdi.Format(ddi)),
                    new XAttribute("B", ((long)Math.Round(total, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("C", item.Element)));
        task.Add(time);
        root.Add(task);

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "TASKDATA/TASKDATA.XML", root);
            if (request.LocalFieldId is { } fieldId)
                Add(archive, "TASKDATA/LINKLIST.XML", new XElement("ISO11783_LinkList",
                    new XAttribute("VersionMajor", "4"), new XAttribute("VersionMinor", "3"),
                    new XAttribute("ManagementSoftwareManufacturer", "MurimiOS"),
                    new XAttribute("ManagementSoftwareVersion", Text(request.SoftwareVersion, 32)),
                    new XAttribute("FileVersion", "1"), new XAttribute("DataTransferOrigin", "1"),
                    new XElement("LGP", new XAttribute("A", "LGP1"), new XAttribute("B", "1"), new XAttribute("E", "MurimiOS identifiers"),
                        new XElement("LNK", new XAttribute("A", "PFD1"), new XAttribute("B", fieldId.ToString("D")), new XAttribute("C", "Field")))));
        }
        return output.ToArray();
    }

    /// <summary>The operation type a provider-generated task's designator starts with, if it is one of the known types.</summary>
    public static string? OperationType(string designator)
    {
        string first = designator.Split(' ', 2)[0];
        return KnownOperationTypes.FirstOrDefault(type => type.Equals(first, StringComparison.OrdinalIgnoreCase));
    }

    public static readonly IReadOnlyList<string> KnownOperationTypes = ["Seeding", "Application", "Harvest", "Tillage"];

    private static int? TotalDdi(string? unit) => unit switch
    {
        "L" => IsoXmlDdi.TotalVolume,
        "kg" => IsoXmlDdi.TotalMass,
        "each" => IsoXmlDdi.TotalCount,
        _ => null
    };

    private static long SquareMetres(decimal hectares) => (long)Math.Round(hectares * 10_000m, MidpointRounding.AwayFromZero);

    private static string Timestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static void Add(ZipArchive archive, string name, XElement root)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using Stream stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true });
        new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(writer);
    }

    private static string Text(string value, int maximum)
    {
        string text = string.Concat((value ?? string.Empty).Where(character => !char.IsControl(character))).Trim();
        return text.Length <= maximum ? text : text[..maximum];
    }
}
