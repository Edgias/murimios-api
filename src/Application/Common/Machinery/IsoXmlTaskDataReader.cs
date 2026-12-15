using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.Common.Machinery;

/// <summary>
/// Reads the supported subset of an ISO 11783-10 TASKDATA set (version 3 or 4) from a zip archive or a bare
/// TASKDATA.XML. XML parsing is hardened: DTDs and external entities are refused, and document size,
/// element count, nesting depth, archive entry count and decompressed size are bounded.
/// Binary time logs and grids (*.BIN) are listed as skipped and not read.
/// </summary>
public static class IsoXmlTaskDataReader
{
    public const string Version = "isoxml-reader-v1";
    public const long MaximumArchiveBytes = 52_428_800;
    public const long MaximumXmlBytes = 20_971_520;
    public const int MaximumArchiveEntries = 2_000;
    public const int MaximumElements = 250_000;
    public const int MaximumDepth = 16;
    public const int MaximumExternalFiles = 200;
    public const int MaximumTasks = 1_000;

    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    public static IsoXmlTaskData Read(ReadOnlyMemory<byte> content)
    {
        if (content.Length == 0) throw new IsoXmlParseException("empty_task_data", "The task file is empty.");
        if (content.Length > MaximumArchiveBytes)
            throw new IsoXmlParseException("task_data_too_large", "The task file exceeds 50 MiB.");
        if (!IsZip(content.Span))
        {
            if (content.Length > MaximumXmlBytes)
                throw new IsoXmlParseException("task_data_too_large", "TASKDATA.XML exceeds 20 MiB.");
            return Parse(LoadXml(content.ToArray(), "TASKDATA.XML"), _ => null, null, []);
        }

        try
        {
            using var archive = new ZipArchive(new MemoryStream(content.ToArray(), writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaximumArchiveEntries)
                throw new IsoXmlParseException("archive_too_many_entries", $"The archive holds more than {MaximumArchiveEntries} entries.");
            ZipArchiveEntry[] entries = archive.Entries.Where(entry => !IsResourceFork(entry.FullName) && entry.Name.Length > 0).ToArray();
            ZipArchiveEntry taskData = entries.Where(entry => entry.Name.Equals("TASKDATA.XML", StringComparison.OrdinalIgnoreCase))
                .OrderBy(entry => entry.FullName.Count(character => character == '/'))
                .FirstOrDefault() ?? throw new IsoXmlParseException("missing_taskdata", "The archive does not contain TASKDATA.XML.");
            string directory = taskData.FullName[..^taskData.Name.Length];
            long budget = MaximumArchiveBytes;
            ZipArchiveEntry? Sibling(string name) => entries.FirstOrDefault(entry =>
                entry.FullName.Equals(directory + name, StringComparison.OrdinalIgnoreCase));
            XDocument? External(string name) => Sibling(name) is { } entry
                ? LoadXml(ReadEntry(entry, ref budget), entry.Name)
                : null;
            string[] skipped = entries.Where(entry => entry.Name.EndsWith(".BIN", StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.FullName).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            XDocument root = LoadXml(ReadEntry(taskData, ref budget), taskData.Name);
            XDocument? links = External("LINKLIST.XML");
            return Parse(root, External, links, skipped);
        }
        catch (InvalidDataException)
        {
            throw new IsoXmlParseException("invalid_archive", "The task file is not a readable zip archive.");
        }
    }

    private static IsoXmlTaskData Parse(XDocument document, Func<string, XDocument?> external, XDocument? linkList,
        IReadOnlyList<string> skipped)
    {
        XElement root = document.Root ?? throw new IsoXmlParseException("invalid_isoxml", "TASKDATA.XML has no root element.");
        if (!root.Name.LocalName.Equals("ISO11783_TaskData", StringComparison.Ordinal))
            throw new IsoXmlParseException("invalid_isoxml", "The root element must be ISO11783_TaskData.");
        int major = Int(root, "VersionMajor") ?? throw new IsoXmlParseException("invalid_isoxml", "VersionMajor is required.");
        int minor = Int(root, "VersionMinor") ?? 0;
        if (major is not (3 or 4))
            throw new IsoXmlParseException("unsupported_isoxml_version", $"ISOXML version {major} is not supported; use version 3 or 4.");

        var elements = new List<XElement>(root.Elements());
        XElement[] references = root.Elements("XFR").ToArray();
        if (references.Length > MaximumExternalFiles)
            throw new IsoXmlParseException("too_many_external_files", $"More than {MaximumExternalFiles} external files are referenced.");
        foreach (XElement reference in references)
        {
            string name = Attr(reference, "A") ?? throw new IsoXmlParseException("invalid_isoxml", "An XFR element has no file name.");
            if (name.Length > 8 || !name.All(char.IsAsciiLetterOrDigit))
                throw new IsoXmlParseException("invalid_isoxml", $"External file name '{name}' is not a valid ISOXML file name.");
            XDocument file = external(name + ".XML")
                ?? throw new IsoXmlParseException("missing_external_file", $"The external file {name}.XML is missing.");
            if (file.Root is not { } fileRoot || fileRoot.Name.LocalName != "XFC")
                throw new IsoXmlParseException("invalid_isoxml", $"{name}.XML must have an XFC root element.");
            elements.AddRange(fileRoot.Elements());
        }

        IsoXmlPartfield[] partfields = elements.Where(element => element.Name.LocalName == "PFD").Select(ReadPartfield).ToArray();
        IsoXmlProduct[] products = elements.Where(element => element.Name.LocalName == "PDT")
            .Select(element => new IsoXmlProduct(RequiredId(element), Attr(element, "B") ?? RequiredId(element))).ToArray();
        IsoXmlTask[] tasks = elements.Where(element => element.Name.LocalName == "TSK").Select(ReadTask).ToArray();
        if (tasks.Length > MaximumTasks)
            throw new IsoXmlParseException("too_many_tasks", $"A task file may hold at most {MaximumTasks} tasks.");
        foreach (var duplicate in tasks.GroupBy(task => task.Id, StringComparer.Ordinal).Where(group => group.Count() > 1))
            throw new IsoXmlParseException("duplicate_task_id", $"Task id {duplicate.Key} occurs more than once.");

        return new IsoXmlTaskData(major, minor,
            Join(Attr(root, "ManagementSoftwareManufacturer"), Attr(root, "ManagementSoftwareVersion")),
            Join(Attr(root, "TaskControllerManufacturer"), Attr(root, "TaskControllerVersion")),
            partfields, products, tasks, ReadLinks(linkList), skipped);
    }

    private static IsoXmlPartfield ReadPartfield(XElement element)
    {
        var polygons = new List<Polygon>();
        foreach (XElement polygon in element.Elements("PLN").Where(value => Attr(value, "A") == "1"))
        {
            LinearRing? shell = null;
            var holes = new List<LinearRing>();
            foreach (XElement line in polygon.Elements("LSG"))
            {
                string? type = Attr(line, "A");
                if (type is not ("1" or "2")) continue;
                LinearRing? ring = ReadRing(line);
                if (ring is null) continue;
                if (type == "1" && shell is null) shell = ring;
                else if (type == "2") holes.Add(ring);
            }
            if (shell is not null) polygons.Add(Factory.CreatePolygon(shell, holes.ToArray()));
        }
        MultiPolygon? boundary = polygons.Count == 0 ? null : Factory.CreateMultiPolygon(polygons.ToArray());
        return new IsoXmlPartfield(RequiredId(element), Attr(element, "B"), Attr(element, "C") ?? RequiredId(element),
            Long(element, "D"), boundary);
    }

    private static LinearRing? ReadRing(XElement line)
    {
        var coordinates = new List<Coordinate>();
        foreach (XElement point in line.Elements("PNT"))
        {
            if (!double.TryParse(Attr(point, "C"), NumberStyles.Float, CultureInfo.InvariantCulture, out double north)
                || !double.TryParse(Attr(point, "D"), NumberStyles.Float, CultureInfo.InvariantCulture, out double east)
                || !double.IsFinite(north) || !double.IsFinite(east) || Math.Abs(north) > 90 || Math.Abs(east) > 180)
                continue;
            coordinates.Add(new Coordinate(east, north));
        }
        if (coordinates.Count > 0 && !coordinates[0].Equals2D(coordinates[^1])) coordinates.Add(coordinates[0].Copy());
        if (coordinates.Count < 4 || coordinates.Select(value => (value.X, value.Y)).Distinct().Count() < 3) return null;
        return Factory.CreateLinearRing(coordinates.ToArray());
    }

    private static IsoXmlTask ReadTask(XElement element)
    {
        IsoXmlProductAllocation[] allocations = element.Elements("PAN").Select(value => new IsoXmlProductAllocation(
            Attr(value, "A") ?? throw new IsoXmlParseException("invalid_isoxml", "A product allocation has no product reference."),
            Ddi(value, "B"), Long(value, "C"), Int(value, "D"), Attr(value, "E"))).ToArray();
        IsoXmlTreatmentZone[] zones = element.Elements("TZN").Select(zone => new IsoXmlTreatmentZone(
            Int(zone, "A") ?? 0, Attr(zone, "B"),
            zone.Elements("PDV").Where(value => Ddi(value, "A").HasValue && Long(value, "B").HasValue)
                .Select(value => new IsoXmlProcessValue(Ddi(value, "A")!.Value, Long(value, "B")!.Value, Attr(value, "C")))
                .ToArray())).ToArray();
        IsoXmlTimeRecord[] times = element.Elements("TIM").Select(ReadTime).Where(value => value is not null)
            .Select(value => value!).ToArray();
        string[] logs = element.Elements("TLG").Select(value => Attr(value, "A")).Where(value => value is not null)
            .Select(value => value!).ToArray();
        return new IsoXmlTask(RequiredId(element), Attr(element, "B") ?? RequiredId(element), Int(element, "G"),
            Attr(element, "E"), allocations, zones, Int(element, "H"), times, logs);
    }

    private static IsoXmlTimeRecord? ReadTime(XElement element)
    {
        IsoXmlTimestamp? start = Timestamp(Attr(element, "A"));
        if (start is null) return null;
        IsoXmlDataLogValue[] values = element.Elements("DLV").Where(value => Ddi(value, "A").HasValue && Long(value, "B").HasValue)
            .Select(value => new IsoXmlDataLogValue(Ddi(value, "A")!.Value, Long(value, "B")!.Value, Attr(value, "C")))
            .ToArray();
        return new IsoXmlTimeRecord(start, Timestamp(Attr(element, "B")), Long(element, "C"), Int(element, "D") ?? 0, values);
    }

    private static IReadOnlyDictionary<string, Guid> ReadLinks(XDocument? document)
    {
        var links = new Dictionary<string, Guid>(StringComparer.Ordinal);
        if (document?.Root is not { } root || root.Name.LocalName != "ISO11783_LinkList") return links;
        // Link group type 1 holds UUIDs. Other groups (manufacturer-specific, URIs) are ignored.
        foreach (XElement group in root.Elements("LGP").Where(group => Attr(group, "B") == "1"))
        foreach (XElement link in group.Elements("LNK"))
            if (Attr(link, "A") is { } objectId && Guid.TryParse(Attr(link, "B"), out Guid value) && value != Guid.Empty)
                links.TryAdd(objectId, value);
        return links;
    }

    /// <summary>Loads XML with DTDs, external resolution and processing instructions disabled, then bounds depth and element count.</summary>
    internal static XDocument LoadXml(byte[] xml, string name)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumXmlBytes,
            MaxCharactersFromEntities = 1_024,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true
        };
        try
        {
            using (XmlReader scan = XmlReader.Create(new MemoryStream(xml, writable: false), settings))
            {
                int count = 0;
                while (scan.Read())
                {
                    if (scan.NodeType != XmlNodeType.Element) continue;
                    if (scan.Depth >= MaximumDepth)
                        throw new IsoXmlParseException("xml_too_deep", $"{name} nests elements deeper than {MaximumDepth} levels.");
                    if (++count > MaximumElements)
                        throw new IsoXmlParseException("xml_too_many_elements", $"{name} holds more than {MaximumElements} elements.");
                }
            }
            using XmlReader reader = XmlReader.Create(new MemoryStream(xml, writable: false), settings);
            return XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException exception)
        {
            throw new IsoXmlParseException("invalid_xml", $"{name} is not well-formed or uses a DTD: {exception.Message}");
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, ref long budget)
    {
        long limit = Math.Min(MaximumXmlBytes, budget);
        if (entry.Length > limit)
            throw new IsoXmlParseException("archive_entry_too_large", $"The archived entry '{entry.Name}' is too large.");
        using Stream source = entry.Open();
        using var destination = new MemoryStream();
        byte[] buffer = new byte[81_920];
        int read;
        // The declared size can lie, so the decompressed bytes are counted as well.
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (destination.Length + read > limit)
                throw new IsoXmlParseException("archive_entry_too_large", $"The archived entry '{entry.Name}' is too large.");
            destination.Write(buffer, 0, read);
        }
        budget -= destination.Length;
        return destination.ToArray();
    }

    private static IsoXmlTimestamp? Timestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string text = value.Trim();
        bool hasOffset = text.EndsWith('Z') || text.EndsWith('z')
            || (text.Length > 6 && (text[^6] is '+' or '-') && text[^3] == ':');
        if (hasOffset)
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset withOffset)
                ? new IsoXmlTimestamp(withOffset.DateTime, withOffset.Offset)
                : null;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime local)
            ? new IsoXmlTimestamp(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), null)
            : null;
    }

    private static string RequiredId(XElement element) => Attr(element, "A") is { Length: > 0 and <= 64 } id
        ? id
        : throw new IsoXmlParseException("invalid_isoxml", $"A {element.Name.LocalName} element has no valid id.");

    private static string? Attr(XElement element, string name)
    {
        string? value = element.Attribute(name)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static int? Int(XElement element, string name) =>
        int.TryParse(Attr(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : null;

    private static long? Long(XElement element, string name) =>
        long.TryParse(Attr(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? value : null;

    private static int? Ddi(XElement element, string name) =>
        int.TryParse(Attr(element, name), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value) ? value : null;

    private static string? Join(string? manufacturer, string? version) => manufacturer is null
        ? version
        : version is null ? manufacturer : $"{manufacturer} {version}";

    private static bool IsZip(ReadOnlySpan<byte> content) => content.Length >= 4 && content[0] == 0x50 && content[1] == 0x4b;

    private static bool IsResourceFork(string name) =>
        name.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(name).StartsWith("._", StringComparison.Ordinal);
}
