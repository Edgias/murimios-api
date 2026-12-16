using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Application.UnitTests;

public sealed class IsoXmlTaskDataTests
{
    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    [Fact]
    public void Version_3_task_data_reads_tasks_partfields_products_times_and_totals()
    {
        byte[] archive = IsoXmlFixtures.Zip(
            ("TASKDATA/TASKDATA.XML", Encoding.UTF8.GetBytes(IsoXmlFixtures.Version3)),
            ("TASKDATA/TLG00001.BIN", new byte[] { 1, 2, 3 }),
            ("TASKDATA/TLG00001.XML", Encoding.UTF8.GetBytes("<TIM/>")));

        IsoXmlTaskData data = IsoXmlTaskDataReader.Read(archive);

        Assert.Equal(3, data.VersionMajor);
        Assert.Equal("Test FMIS 1.2", data.ManagementSoftware);
        Assert.Equal("Test TC 7", data.TaskController);
        Assert.Equal(["TASKDATA/TLG00001.BIN"], data.SkippedBinaryFiles);
        IsoXmlPartfield partfield = Assert.Single(data.Partfields);
        Assert.Equal(("PFD1", "NORTH-01", "North block", 100_000L), (partfield.Id, partfield.Code, partfield.Designator, partfield.AreaSquareMetres));
        Assert.NotNull(partfield.Boundary);
        Assert.True(partfield.Boundary!.IsValid);
        Assert.Equal(5, partfield.Boundary.NumPoints);
        Assert.Equal("Urea 46", Assert.Single(data.Products).Designator);

        IsoXmlTask task = Assert.Single(data.Tasks);
        Assert.Equal(("TSK1", "Top dressing", 4, "PFD1"), (task.Id, task.Designator, task.Status, task.PartfieldId));
        Assert.Equal(["TLG00001"], task.TimeLogs);
        Assert.Equal("DET2", Assert.Single(task.Allocations).DeviceElementId);
        Assert.Equal(2, task.Times.Count);
        IsoXmlTimeRecord last = task.Times[1];
        Assert.Null(last.Start.Offset);
        Assert.Equal(new DateTime(2026, 11, 2, 10, 0, 0), last.Start.Value);
        Assert.Contains(last.Values, value => value is { Ddi: IsoXmlDdi.TotalMass, Value: 250, DeviceElementId: "DET2" });
        Assert.Contains(last.Values, value => value is { Ddi: IsoXmlDdi.TotalArea, Value: 98_000 });
    }

    [Fact]
    public void Version_4_task_data_merges_external_files_and_reads_uuid_links()
    {
        byte[] archive = IsoXmlFixtures.Zip(
            ("TASKDATA.XML", IsoXmlFixtures.Version4),
            ("PFD00001.XML", IsoXmlFixtures.Version4External),
            ("LINKLIST.XML", IsoXmlFixtures.Version4LinkList));

        IsoXmlTaskData data = IsoXmlTaskDataReader.Read(archive);

        Assert.Equal((4, 3), (data.VersionMajor, data.VersionMinor));
        Assert.Equal("South block", Assert.Single(data.Partfields).Designator);
        Assert.Equal("Glyphosate 480", Assert.Single(data.Products).Designator);
        // Only UUID link groups (type 1) with valid UUIDs are kept.
        Assert.Equal(Guid.Parse("2b0f1c3e-8a5d-4c1e-9b7a-0d6e4f2a1b3c"), Assert.Single(data.Links).Value);
        Assert.Equal(2, data.Tasks.Count);
        IsoXmlTask spray = data.Tasks[0];
        Assert.Equal(1, spray.DefaultTreatmentZoneCode);
        IsoXmlProcessValue rate = Assert.Single(Assert.Single(spray.TreatmentZones).Values);
        Assert.Equal((150m, "L"), IsoXmlDdi.Rate(rate.Ddi, rate.Value));
        IsoXmlProductAllocation allocation = Assert.Single(spray.Allocations);
        Assert.Equal((IsoXmlDdi.TotalVolume, 180L), (allocation.QuantityDdi, allocation.QuantityValue));
        IsoXmlTimeRecord time = Assert.Single(spray.Times);
        Assert.Equal(TimeSpan.FromHours(2), time.Start.Offset);
        Assert.Equal(3_600, time.DurationSeconds);
        Assert.Empty(data.Tasks[1].Times);
    }

    [Fact]
    public void A_bare_taskdata_xml_is_accepted_without_an_archive()
    {
        IsoXmlTaskData data = IsoXmlTaskDataReader.Read(Encoding.UTF8.GetBytes(IsoXmlFixtures.Version3));
        Assert.Single(data.Tasks);
        Assert.Empty(data.SkippedBinaryFiles);
    }

    [Fact]
    public void Times_without_an_offset_resolve_in_the_farm_time_zone()
    {
        var timestamp = new IsoXmlTimestamp(new DateTime(2026, 11, 2, 10, 0, 0), null);
        TimeZoneInfo harare = TimeZoneInfo.FindSystemTimeZoneById("Africa/Harare");
        Assert.Equal(DateTimeOffset.Parse("2026-11-02T08:00:00Z"), timestamp.Resolve(harare).ToUniversalTime());
    }

    [Fact]
    public void Dtd_and_external_entities_are_refused()
    {
        string hostile = """
            <?xml version="1.0"?>
            <!DOCTYPE ISO11783_TaskData [<!ENTITY secret SYSTEM "file:///etc/passwd">]>
            <ISO11783_TaskData VersionMajor="4" VersionMinor="3"><TSK A="TSK1" B="&secret;"/></ISO11783_TaskData>
            """;
        IsoXmlParseException exception = Assert.Throws<IsoXmlParseException>(() => IsoXmlTaskDataReader.Read(Encoding.UTF8.GetBytes(hostile)));
        Assert.Equal("invalid_xml", exception.Code);
    }

    [Fact]
    public void Excessive_nesting_is_refused()
    {
        string nested = string.Concat(Enumerable.Repeat("<X>", 40)) + string.Concat(Enumerable.Repeat("</X>", 40));
        string xml = $"<ISO11783_TaskData VersionMajor=\"4\">{nested}</ISO11783_TaskData>";
        Assert.Equal("xml_too_deep", Assert.Throws<IsoXmlParseException>(() => IsoXmlTaskDataReader.Read(Encoding.UTF8.GetBytes(xml))).Code);
    }

    [Theory]
    [InlineData("<ISO11783_TaskData VersionMajor=\"2\"/>", "unsupported_isoxml_version")]
    [InlineData("<TaskData VersionMajor=\"4\"/>", "invalid_isoxml")]
    [InlineData("<ISO11783_TaskData VersionMajor=\"4\"><TSK A=\"T\"/><TSK A=\"T\"/></ISO11783_TaskData>", "duplicate_task_id")]
    [InlineData("<ISO11783_TaskData VersionMajor=\"4\"><XFR A=\"PFD00001\"/></ISO11783_TaskData>", "missing_external_file")]
    [InlineData("<ISO11783_TaskData VersionMajor=\"4\"><XFR A=\"../etc\"/></ISO11783_TaskData>", "invalid_isoxml")]
    public void Invalid_task_data_is_reported_with_a_code(string xml, string code) =>
        Assert.Equal(code, Assert.Throws<IsoXmlParseException>(() => IsoXmlTaskDataReader.Read(Encoding.UTF8.GetBytes(xml))).Code);

    [Fact]
    public void An_archive_without_taskdata_is_refused()
    {
        byte[] archive = IsoXmlFixtures.Zip(("readme.txt", "no task data"));
        Assert.Equal("missing_taskdata", Assert.Throws<IsoXmlParseException>(() => IsoXmlTaskDataReader.Read(archive)).Code);
    }

    [Theory]
    [InlineData(150, "L", IsoXmlDdi.SetpointVolumePerArea, 1_500_000L)]
    [InlineData(200, "kg", IsoXmlDdi.SetpointMassPerArea, 20_000L)]
    [InlineData(80_000, "each", IsoXmlDdi.SetpointCountPerArea, 8_000L)]
    public void Planned_rates_encode_and_decode_symmetrically(decimal perHectare, string unit, int ddi, long raw)
    {
        Assert.Equal((ddi, raw), IsoXmlDdi.EncodeRate(perHectare, unit));
        Assert.Equal((perHectare, unit), IsoXmlDdi.Rate(ddi, raw));
    }

    [Fact]
    public void Exported_task_data_reads_back_with_its_links_boundary_and_rates()
    {
        Guid farmId = Guid.NewGuid(), fieldId = Guid.NewGuid(), workOrderId = Guid.NewGuid(), inputId = Guid.NewGuid();
        MultiPolygon boundary = Factory.CreateMultiPolygon([Factory.CreatePolygon([
            new Coordinate(31.0, -17.8), new Coordinate(31.01, -17.8), new Coordinate(31.01, -17.79),
            new Coordinate(31.0, -17.79), new Coordinate(31.0, -17.8)])]);
        byte[] archive = IsoXmlTaskDataWriter.Write(new IsoXmlExportRequest("1.0.0", farmId, "Home farm", fieldId,
            "A field name that is longer than thirty-two characters", boundary, 112.5m, workOrderId, "WO-0007", "Top dressing",
            [new IsoXmlExportProduct(inputId, "Urea 46", 200m, "kg")]));

        using (var zip = new ZipArchive(new MemoryStream(archive)))
            Assert.Equal(["TASKDATA/LINKLIST.XML", "TASKDATA/TASKDATA.XML"], zip.Entries.Select(entry => entry.FullName).Order());
        IsoXmlTaskData data = IsoXmlTaskDataReader.Read(archive);

        Assert.Equal(4, data.VersionMajor);
        Assert.Equal(fieldId, data.Links["PFD1"]);
        Assert.Equal(workOrderId, data.Links[IsoXmlTaskDataWriter.TaskId]);
        Assert.Equal(inputId, data.Links["PDT1"]);
        Assert.Equal(farmId, data.Links["FRM1"]);
        IsoXmlPartfield partfield = Assert.Single(data.Partfields);
        Assert.Equal(32, partfield.Designator.Length);
        Assert.Equal(1_125_000, partfield.AreaSquareMetres);
        Assert.True(partfield.Boundary!.EqualsTopologically(boundary));
        IsoXmlTask task = Assert.Single(data.Tasks);
        Assert.Equal(("WO-0007 Top dressing", "PFD1", 1), (task.Designator, task.PartfieldId, task.Status));
        Assert.Equal("PDT1", Assert.Single(task.Allocations).ProductId);
        IsoXmlProcessValue rate = Assert.Single(Assert.Single(task.TreatmentZones).Values);
        Assert.Equal((200m, "kg"), IsoXmlDdi.Rate(rate.Ddi, rate.Value));
        Assert.Empty(task.Times);
    }

    [Fact]
    public void Export_refuses_products_without_a_machine_rate_unit() =>
        Assert.Throws<ArgumentException>(() => IsoXmlTaskDataWriter.Write(new IsoXmlExportRequest("1", Guid.NewGuid(), "F",
            Guid.NewGuid(), "Field", Factory.CreateMultiPolygon([Factory.CreatePolygon([new Coordinate(0, 0), new Coordinate(1, 0),
                new Coordinate(1, 1), new Coordinate(0, 0)])]), 1m, Guid.NewGuid(), "WO-1", "Work",
            [new IsoXmlExportProduct(Guid.NewGuid(), "Labour", 2m, "min")])));
}
