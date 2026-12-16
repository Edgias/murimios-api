using System.IO.Compression;
using System.Text;

namespace EdgIQ.MurimiOS.Application.UnitTests;

/// <summary>Small hand-written ISO 11783-10 TASKDATA sets used by the ISOXML reader tests.</summary>
internal static class IsoXmlFixtures
{
    /// <summary>Version 3: one executed task on one partfield with one product, totals in the time record, and a binary time log.</summary>
    public const string Version3 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ISO11783_TaskData VersionMajor="3" VersionMinor="3" ManagementSoftwareManufacturer="Test FMIS" ManagementSoftwareVersion="1.2" TaskControllerManufacturer="Test TC" TaskControllerVersion="7" DataTransferOrigin="2">
          <CTR A="CTR1" B="Customer"/>
          <FRM A="FRM1" B="Home farm" I="CTR1"/>
          <PFD A="PFD1" B="NORTH-01" C="North block" D="100000" F="FRM1">
            <PLN A="1" B="Boundary">
              <LSG A="1">
                <PNT A="2" C="-17.800000" D="31.000000"/>
                <PNT A="2" C="-17.800000" D="31.010000"/>
                <PNT A="2" C="-17.790000" D="31.010000"/>
                <PNT A="2" C="-17.790000" D="31.000000"/>
              </LSG>
            </PLN>
          </PFD>
          <PDT A="PDT1" B="Urea 46"/>
          <TSK A="TSK1" B="Top dressing" D="FRM1" E="PFD1" G="4">
            <PAN A="PDT1" E="DET2"/>
            <TIM A="2026-11-02T08:00:00" B="2026-11-02T09:00:00" D="4">
              <DLV A="0051" B="120" C="DET2"/>
              <DLV A="0074" B="40000" C="DET1"/>
            </TIM>
            <TIM A="2026-11-02T10:00:00" B="2026-11-02T11:30:00" D="4">
              <DLV A="0051" B="250" C="DET2"/>
              <DLV A="0074" B="98000" C="DET1"/>
            </TIM>
            <TLG A="TLG00001"/>
          </TSK>
        </ISO11783_TaskData>
        """;

    /// <summary>Version 4: partfields and products in an external file, a link list, a planned rate and two tasks.</summary>
    public const string Version4 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ISO11783_TaskData VersionMajor="4" VersionMinor="3" ManagementSoftwareManufacturer="Test FMIS" ManagementSoftwareVersion="2.0" DataTransferOrigin="2">
          <AFE A="LINKLIST.XML" B="2" C="Test" D="1" E="1"/>
          <XFR A="PFD00001" B="1"/>
          <TSK A="TSK7" B="Spray" E="PFD1" G="4" H="1">
            <TZN A="1" B="Default">
              <PDV A="0001" B="1500000" C="PDT1"/>
            </TZN>
            <PAN A="PDT1" B="0050" C="180"/>
            <TIM A="2026-11-03T06:30:00+02:00" C="3600" D="4"/>
          </TSK>
          <TSK A="TSK8" B="Planned only" E="PFD9" G="1"/>
        </ISO11783_TaskData>
        """;

    public const string Version4External = """
        <?xml version="1.0" encoding="UTF-8"?>
        <XFC>
          <PFD A="PFD1" C="South block" D="50000">
            <PLN A="1">
              <LSG A="1">
                <PNT A="2" C="-17.810000" D="31.000000"/>
                <PNT A="2" C="-17.810000" D="31.005000"/>
                <PNT A="2" C="-17.805000" D="31.005000"/>
                <PNT A="2" C="-17.810000" D="31.000000"/>
              </LSG>
            </PLN>
          </PFD>
          <PDT A="PDT1" B="Glyphosate 480"/>
        </XFC>
        """;

    public const string Version4LinkList = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ISO11783_LinkList VersionMajor="4" VersionMinor="3" ManagementSoftwareManufacturer="Test" ManagementSoftwareVersion="1" FileVersion="1" DataTransferOrigin="1">
          <LGP A="LGP1" B="1">
            <LNK A="PFD1" B="2b0f1c3e-8a5d-4c1e-9b7a-0d6e4f2a1b3c"/>
            <LNK A="TSK7" B="not-a-uuid"/>
          </LGP>
          <LGP A="LGP2" B="2">
            <LNK A="PDT1" B="9f1e2d3c-4b5a-6978-8a9b-0c1d2e3f4a5b"/>
          </LGP>
        </ISO11783_LinkList>
        """;

    public static byte[] Zip(params (string Name, string Content)[] entries) => Zip(entries.Select(entry => (entry.Name, Encoding.UTF8.GetBytes(entry.Content))).ToArray());

    public static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in entries)
            {
                using Stream stream = archive.CreateEntry(name).Open();
                stream.Write(content);
            }
        }
        return output.ToArray();
    }
}
