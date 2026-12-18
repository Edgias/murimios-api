using System.IO.Compression;
using System.Text;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests.Cnh;

/// <summary>
/// Recorded-shape CNH FieldOps responses for one staging company (ACC000001111): one grower and farm with two fields
/// (one with an inner boundary), three vehicles of which one belongs to another company, four operations over two
/// pages (one ISOXML file, two CN1 files, one unsupported type) and a two-page ISO 15143-3 XML fleet snapshot.
/// Shapes follow CNH's FieldOps OpenAPI document 1.0.0. No test calls CNH.
/// </summary>
internal static class CnhFixtures
{
    public const string Company = "ACC000001111";
    public const string Api = "https://stg.api-data.cnh.com/v1";
    public const string TractorVin = "1DW744KXKBE641036";
    public const string CombineVin = "YJG238001";
    public const string OtherCompanyVin = "ZZZ999000111";
    public const string IsoXmlFileId = "6c8c45b4-a000-4796-9d77-fcb8b789648b";
    public const string FleetPage2Url = Api + "/Fleet/2";

    /// <summary>Text routes by path (or path and pageNumber); binary routes are in <see cref="Files"/>.</summary>
    public static Dictionary<string, string> Routes() => new()
    {
        ["/v1/companies"] = Companies,
        ["/v1/equipment"] = Equipment,
        [$"/v1/companies/{Company}/growers"] = Growers,
        [$"/v1/companies/{Company}/growers/G1/farms"] = Farms,
        [$"/v1/companies/{Company}/farms/FM1/fields"] = Fields,
        [$"/v1/companies/{Company}/fields/FLD1/boundaries"] = Fld1Boundaries,
        [$"/v1/companies/{Company}/fields/FLD2/boundaries"] = Fld2Boundaries,
        [$"/v1/companies/{Company}/boundaries/B1"] = B1,
        [$"/v1/companies/{Company}/boundaries/B2"] = B2,
        [$"/v1/companies/{Company}/boundaries/B3"] = B3,
        [$"/v1/companies/{Company}/operationsByVehicle?pageNumber=1"] = OperationsPage1,
        [$"/v1/companies/{Company}/operationsByVehicle?pageNumber=2"] = OperationsPage2,
        ["/v1/Fleet/1"] = FleetPage1,
        ["/v1/Fleet/2"] = FleetPage2
    };

    public static Dictionary<string, byte[]> Files() => new()
    {
        [$"/v1/companies/{Company}/files/{IsoXmlFileId}/download"] = SprayingTaskData()
    };

    public const string Companies = """
        {"companies":[{"id":"ACC000001111","companyName":"Murimi Estates"},{"id":"ACC000002222","companyName":"Neighbour Farms"}]}
        """;

    public const string Equipment = """
        {"equipment":[
          {"vin":"1DW744KXKBE641036","nickName":"Magnum 380","companyName":"Murimi Estates","companyId":"ACC000001111","brand":"CSAG",
           "model":"Magnum 380 Rowtrac","productLine":"TRACTORS","productType":"AGRICULTURAL",
           "devices":[{"type":"modem","model":"PCM","serialNumber":"426452935"},{"type":"display","model":"AFS Pro 1200","fileType":"ISOXML","fileTransferEnabled":true}]},
          {"vin":"YJG238001","nickName":"CR8.90","companyName":"Murimi Estates","companyId":"ACC000001111","brand":"NHAG",
           "model":"CR8.90","productLine":"COMBINES","productType":"AGRICULTURAL","devices":[]},
          {"vin":"ZZZ999000111","nickName":"Neighbour tractor","companyName":"Neighbour Farms","companyId":"ACC000002222","brand":"CSAG",
           "model":"Puma 185","productLine":"TRACTORS","productType":"AGRICULTURAL","devices":[]}
        ]}
        """;

    public const string Growers = """
        {"companyId":"ACC000001111","growers":[{"id":"G1","name":"Murimi Estates","createdDate":"2025-11-28T11:27:36Z","modifiedDate":"2026-05-24T10:47:51Z"}]}
        """;

    public const string Farms = """
        {"companyId":"ACC000001111","growerId":"G1","farms":[{"id":"FM1","name":"Home farm","createdDate":"2025-06-20T14:16:22Z","modifiedDate":"2026-05-24T10:47:51Z"}]}
        """;

    public const string Fields = """
        {"companyId":"ACC000001111","growerId":"G1","farmId":"FM1","fields":[
          {"id":"FLD1","name":"North 40","boundaryCount":2,"createdDate":"2025-11-28T11:27:36Z","modifiedDate":"2026-10-01T00:00:00Z"},
          {"id":"FLD2","name":"River","boundaryCount":1,"createdDate":"2025-08-03T07:57:49Z","modifiedDate":"2026-08-03T07:57:49Z"}]}
        """;

    public const string Fld1Boundaries = """
        {"companyId":"ACC000001111","fieldId":"FLD1","boundaries":[
          {"id":"B1","area":200000,"boundaryType":"OUTER","createdDate":"2025-11-28T11:27:36Z","modifiedDate":"2026-10-01T00:00:00Z"},
          {"id":"B2","passible":false,"area":20000,"boundaryType":"INNER","createdDate":"2025-11-28T11:27:36Z","modifiedDate":"2026-10-01T00:00:00Z"}]}
        """;

    public const string Fld2Boundaries = """
        {"companyId":"ACC000001111","fieldId":"FLD2","boundaries":[
          {"id":"B3","area":150000,"boundaryType":"OUTER","createdDate":"2025-08-03T07:57:49Z","modifiedDate":"2026-08-03T07:57:49Z"}]}
        """;

    /// <summary>The documented example shape: a Polygon whose coordinates are a single list of positions, not closed.</summary>
    public const string B1 = """
        {"companyId":"ACC000001111","growerId":"G1","farmId":"FM1","fieldId":"FLD1","boundaryId":"B1","area":200000,"boundaryType":"OUTER",
         "createdDate":"2025-11-28T11:27:36Z","modifiedDate":"2026-10-01T00:00:00Z","type":"Polygon",
         "coordinates":[[31.0,-17.8],[31.01,-17.8],[31.01,-17.79],[31.0,-17.79]],"boundingBox":[31.0,-17.8,31.01,-17.79]}
        """;

    public const string B2 = """
        {"companyId":"ACC000001111","fieldId":"FLD1","boundaryId":"B2","passible":false,"area":20000,"boundaryType":"INNER",
         "createdDate":"2025-11-28T11:27:36Z","modifiedDate":"2026-10-01T00:00:00Z","type":"Polygon",
         "coordinates":[[[31.004,-17.796],[31.006,-17.796],[31.006,-17.794],[31.004,-17.794],[31.004,-17.796]]]}
        """;

    public const string B3 = """
        {"companyId":"ACC000001111","fieldId":"FLD2","boundaryId":"B3","area":150000,"boundaryType":"OUTER",
         "createdDate":"2025-08-03T07:57:49Z","modifiedDate":"2026-08-03T07:57:49Z","type":"Polygon",
         "coordinates":[[[31.02,-17.8],[31.03,-17.8],[31.03,-17.79],[31.02,-17.8]]]}
        """;

    public const string OperationsPage1 = """
        {"companyId":"ACC000001111","operationsByVehicles":[
          {"id":"op-spray-1","fieldIds":["FLD1"],"vin":"1DW744KXKBE641036","fileId":"6c8c45b4-a000-4796-9d77-fcb8b789648b","fileFormat":"ISOXML",
           "operationType":"Spraying","crop":"Maize","cropSeason":"2026","startDate":"2026-12-10T08:00:00Z","endDate":"2026-12-10T11:00:00Z",
           "createdDate":"2026-12-10T12:00:00Z","modifiedDate":"2026-12-10T12:00:00Z"},
          {"id":"op-plant-1","fieldIds":["FLD2"],"vin":"1DW744KXKBE641036","fileId":"d290f1ee-6c54-4b01-90e6-d701748f0852","fileFormat":"CN1",
           "operationType":"Planting","crop":"Maize","cropSeason":"2026","startDate":"2026-11-20T07:00:00Z","endDate":"2026-11-20T15:00:00Z",
           "createdDate":"2026-11-20T16:00:00Z","modifiedDate":"2026-11-20T16:00:00Z"}],
         "pagination":[{"totalItems":4,"pageNumber":1,"pageSize":100,"totalPageCount":2}],
         "links":[{"rel":"self","href":"https://stg.api-data.cnh.com/v1/companies/ACC000001111/operationsByVehicle?pageNumber=1"}]}
        """;

    public const string OperationsPage2 = """
        {"companyId":"ACC000001111","operationsByVehicles":[
          {"id":"op-harvest-1","fieldIds":["FLD1","FLD2"],"vin":"YJG238001","fileId":"e1","fileFormat":"CN1","operationType":"Harvest",
           "crop":"Soybeans","cropSeason":"2026","startDate":"2026-12-05T09:00:00Z","endDate":"2026-12-05T18:00:00Z",
           "createdDate":"2026-12-05T19:00:00Z","modifiedDate":"2026-12-05T19:00:00Z"},
          {"id":"op-transport-1","fieldIds":["FLD1"],"vin":"YJG238001","operationType":"Transport","startDate":"2026-12-05T19:00:00Z"}],
         "pagination":[{"totalItems":4,"pageNumber":2,"pageSize":100,"totalPageCount":2}],"links":[]}
        """;

    public const string FleetPage1 = """
        <?xml version="1.0" encoding="utf-8"?>
        <Fleet xmlns="http://standards.iso.org/iso/15143/-3" version="1" snapshotTime="2026-12-16T10:05:00Z">
          <Links><rel>self</rel><href>https://stg.api-data.cnh.com/v1/Fleet/1</href></Links>
          <Links><rel>next</rel><href>https://stg.api-data.cnh.com/v1/Fleet/2</href></Links>
          <Equipment>
            <EquipmentHeader><OEMName>CASE IH</OEMName><Model>Magnum 380 Rowtrac</Model><EquipmentID>DW744KXKBE641036</EquipmentID>
              <SerialNumber>1DW744KXKBE641036</SerialNumber><VIN>1DW744KXKBE641036</VIN></EquipmentHeader>
            <Location datetime="2026-12-16T09:58:00Z"><latitude>-17.795</latitude><longitude>31.005</longitude></Location>
            <CumulativeOperatingHours datetime="2026-12-16T10:00:00Z"><Hour>405.3</Hour></CumulativeOperatingHours>
            <FuelRemaining datetime="2026-12-16T09:59:00Z"><Percent>56.3</Percent></FuelRemaining>
          </Equipment>
          <Equipment>
            <EquipmentHeader><OEMName>NEW HOLLAND</OEMName><Model>CR8.90</Model><SerialNumber>YJG238001</SerialNumber><VIN>YJG238001</VIN></EquipmentHeader>
            <CumulativeOperatingHours datetime="2026-12-16T08:00:00Z"><Hour>1210</Hour></CumulativeOperatingHours>
          </Equipment>
        </Fleet>
        """;

    public const string FleetPage2 = """
        <?xml version="1.0" encoding="utf-8"?>
        <Fleet xmlns="http://standards.iso.org/iso/15143/-3" version="1" snapshotTime="2026-12-16T10:05:00Z">
          <Links><rel>self</rel><href>https://stg.api-data.cnh.com/v1/Fleet/2</href></Links>
          <Links><rel>prev</rel><href>https://stg.api-data.cnh.com/v1/Fleet/1</href></Links>
        </Fleet>
        """;

    public const string UnknownMachineFleetPage = """
        <Fleet version="1"><Equipment><EquipmentHeader><VIN>UNKNOWN0001</VIN></EquipmentHeader>
          <CumulativeOperatingHours datetime="2026-12-16T08:00:00Z"><Hour>12</Hour></CumulativeOperatingHours></Equipment></Fleet>
        """;

    /// <summary>
    /// A completed spraying task as a CNH display writes it: one product allocated to the boom (DET2), an effective
    /// time record logging 18 ha worked and 540 L applied, and a binary time log that is not read.
    /// </summary>
    public static byte[] SprayingTaskData()
    {
        const string taskData = """
            <?xml version="1.0" encoding="UTF-8"?>
            <ISO11783_TaskData VersionMajor="4" VersionMinor="2" ManagementSoftwareManufacturer="CNH Industrial" DataTransferOrigin="2">
              <PDT A="PDT1" B="Liberty 280"/>
              <TSK A="TSK1" B="Spraying North 40" G="4">
                <PAN A="PDT1" E="DET2"/>
                <TIM A="2026-12-10T08:00:00Z" B="2026-12-10T11:00:00Z" D="4">
                  <DLV A="0074" B="180000" C="DET1"/>
                  <DLV A="0050" B="540" C="DET2"/>
                </TIM>
                <TLG A="TLG00001"/>
              </TSK>
            </ISO11783_TaskData>
            """;
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("TASKDATA/TASKDATA.XML").Open(), new UTF8Encoding(false)))
                writer.Write(taskData);
            using (Stream bin = archive.CreateEntry("TASKDATA/TLG00001.BIN").Open()) bin.Write([0, 1, 2, 3]);
        }
        return stream.ToArray();
    }
}
