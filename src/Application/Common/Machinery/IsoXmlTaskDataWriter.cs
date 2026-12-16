using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.Common.Machinery;

public sealed record IsoXmlExportRequest(
    string SoftwareVersion,
    Guid FarmId,
    string FarmName,
    Guid FieldId,
    string FieldName,
    MultiPolygon Boundary,
    decimal AreaHectares,
    Guid WorkOrderId,
    string WorkOrderNumber,
    string WorkOrderTitle,
    IReadOnlyList<IsoXmlExportProduct> Products);

/// <summary>A planned product with its rate in a canonical unit (L, kg or each) per hectare.</summary>
public sealed record IsoXmlExportProduct(Guid InputId, string Name, decimal RatePerHectare, string CanonicalUnit);

/// <summary>
/// Writes an ISO 11783-10 version 4 TASKDATA archive for one planned task: a farm, one partfield with its
/// boundary, the planned products, and a task whose default treatment zone carries the setpoint rates.
/// LINKLIST.XML maps the ISOXML object ids to platform UUIDs so a returned file links back to the work order.
/// </summary>
public static class IsoXmlTaskDataWriter
{
    public const string MappingVersion = "isoxml-v4-murimios-1";
    public const int SchemaVersion = 4;
    public const string TaskId = "TSK1";
    private const string Manufacturer = "MurimiOS";

    public static byte[] Write(IsoXmlExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Products.Any(product => IsoXmlDdi.EncodeRate(product.RatePerHectare, product.CanonicalUnit) is null))
            throw new ArgumentException("Every planned product needs a volume, mass or count rate.", nameof(request));

        var links = new List<(string ObjectId, Guid Value, string Designator)>
        {
            ("FRM1", request.FarmId, "Farm"),
            ("PFD1", request.FieldId, "Field"),
            (TaskId, request.WorkOrderId, "Work order")
        };
        var root = new XElement("ISO11783_TaskData",
            new XAttribute("VersionMajor", "4"),
            new XAttribute("VersionMinor", "3"),
            new XAttribute("ManagementSoftwareManufacturer", Manufacturer),
            new XAttribute("ManagementSoftwareVersion", Text(request.SoftwareVersion, 32)),
            new XAttribute("DataTransferOrigin", "1"));
        root.Add(new XElement("AFE",
            new XAttribute("A", "LINKLIST.XML"),
            new XAttribute("B", "2"),
            new XAttribute("C", Manufacturer),
            new XAttribute("D", "1"),
            new XAttribute("E", "1")));
        root.Add(new XElement("FRM", new XAttribute("A", "FRM1"), new XAttribute("B", Text(request.FarmName, 32))));

        var products = new List<(string Id, IsoXmlExportProduct Product)>();
        foreach (IsoXmlExportProduct product in request.Products)
        {
            string id = $"PDT{products.Count + 1}";
            products.Add((id, product));
            links.Add((id, product.InputId, "Agricultural input"));
            root.Add(new XElement("PDT", new XAttribute("A", id), new XAttribute("B", Text(product.Name, 32))));
        }

        long areaSquareMetres = (long)Math.Round(request.AreaHectares * 10_000m, MidpointRounding.AwayFromZero);
        var partfield = new XElement("PFD",
            new XAttribute("A", "PFD1"),
            new XAttribute("C", Text(request.FieldName, 32)),
            new XAttribute("D", areaSquareMetres.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("F", "FRM1"));
        foreach (Polygon polygon in request.Boundary.Geometries.Cast<Polygon>())
        {
            var line = new XElement("PLN", new XAttribute("A", "1"), new XAttribute("B", Text(request.FieldName, 32)));
            line.Add(Ring(polygon.ExteriorRing, "1"));
            foreach (LineString hole in polygon.InteriorRings) line.Add(Ring(hole, "2"));
            partfield.Add(line);
        }
        root.Add(partfield);

        var zone = new XElement("TZN", new XAttribute("A", "1"), new XAttribute("B", "Planned rate"));
        foreach ((string id, IsoXmlExportProduct product) in products)
        {
            (int ddi, long value) = IsoXmlDdi.EncodeRate(product.RatePerHectare, product.CanonicalUnit)!.Value;
            zone.Add(new XElement("PDV",
                new XAttribute("A", IsoXmlDdi.Format(ddi)),
                new XAttribute("B", value.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("C", id)));
        }
        var task = new XElement("TSK",
            new XAttribute("A", TaskId),
            new XAttribute("B", Text($"{request.WorkOrderNumber} {request.WorkOrderTitle}", 32)),
            new XAttribute("D", "FRM1"),
            new XAttribute("E", "PFD1"),
            new XAttribute("G", "1"),
            new XAttribute("H", "1"));
        if (products.Count > 0) task.Add(zone);
        foreach ((string id, _) in products) task.Add(new XElement("PAN", new XAttribute("A", id)));
        root.Add(task);

        var linkList = new XElement("ISO11783_LinkList",
            new XAttribute("VersionMajor", "4"),
            new XAttribute("VersionMinor", "3"),
            new XAttribute("ManagementSoftwareManufacturer", Manufacturer),
            new XAttribute("ManagementSoftwareVersion", Text(request.SoftwareVersion, 32)),
            new XAttribute("FileVersion", "1"),
            new XAttribute("DataTransferOrigin", "1"),
            new XElement("LGP",
                new XAttribute("A", "LGP1"),
                new XAttribute("B", "1"),
                new XAttribute("E", "MurimiOS identifiers"),
                links.Select(link => new XElement("LNK",
                    new XAttribute("A", link.ObjectId),
                    new XAttribute("B", link.Value.ToString("D")),
                    new XAttribute("C", link.Designator)))));

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddXml(archive, "TASKDATA/TASKDATA.XML", root);
            AddXml(archive, "TASKDATA/LINKLIST.XML", linkList);
        }
        return output.ToArray();
    }

    private static XElement Ring(LineString ring, string type)
    {
        var line = new XElement("LSG", new XAttribute("A", type));
        foreach (Coordinate coordinate in ring.Coordinates)
            line.Add(new XElement("PNT",
                new XAttribute("A", "2"),
                new XAttribute("C", coordinate.Y.ToString("0.#########", CultureInfo.InvariantCulture)),
                new XAttribute("D", coordinate.X.ToString("0.#########", CultureInfo.InvariantCulture))));
        return line;
    }

    private static void AddXml(ZipArchive archive, string name, XElement root)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using Stream stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true
        });
        new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(writer);
    }

    private static string Text(string value, int maximum)
    {
        string text = string.Concat((value ?? string.Empty).Where(character => !char.IsControl(character))).Trim();
        return text.Length <= maximum ? text : text[..maximum];
    }
}
