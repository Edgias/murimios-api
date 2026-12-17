namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests.JohnDeere;

/// <summary>
/// Recorded-shape John Deere responses for one sandbox organisation (4321) with two fields, three machines and four
/// completed operations. Shapes follow Deere's published API documents (platform v3 lists with <c>values</c> and
/// <c>links</c>, the Equipment API, and ISO 15143-3 fleet snapshots). No test calls Deere.
/// </summary>
internal static class JohnDeereFixtures
{
    public const string Organization = "4321";
    public const string Platform = "https://sandboxapi.deere.com/platform";
    public const string TractorSerial = "1RW8370RCKD012345";
    public const string CombineVin = "1H0S780SXKS765432";

    public const string FieldsPage1Path = "/platform/organizations/4321/fields";
    public const string FieldsPage2 = Platform + "/organizations/4321/fields?embed=activeBoundary&pageOffset=1";

    public static Dictionary<string, string> Routes() => new()
    {
        ["/isg/equipment"] = Equipment,
        [FieldsPage1Path] = FieldsPage1,
        ["/platform/organizations/4321/fields?embed=activeBoundary&pageOffset=1"] = FieldsPage2Body,
        ["/platform/organizations/4321/fields/F1/fieldOperations"] = F1Operations,
        ["/platform/organizations/4321/fields/F2/fieldOperations"] = F2OperationsPage1,
        ["/platform/organizations/4321/fields/F2/fieldOperations?embed=measurementTypes&pageOffset=1"] = F2OperationsPage2,
        ["/platform/fieldOperations/op-app-1/fieldOperationMachines"] = SprayerMachines,
        ["/Fleet/1"] = FleetPage1,
        ["/Fleet/2"] = FleetPage2,
        ["/platform/organizations"] = Organizations
    };

    public const string Organizations = """
        {"links":[],"total":2,"values":[
          {"@type":"Organization","id":"4321","name":"Murimi Estates","type":"customer","member":true,
           "links":[{"rel":"manage_connections","uri":"https://connections.deere.com/connections/client/organizations/4321"}]},
          {"@type":"Organization","id":"9876","name":"Neighbour Farms","type":"customer","member":true,
           "links":[{"rel":"connections","uri":"https://connections.deere.com/connections/client/select-organizations"}]}
        ]}
        """;

    public const string Equipment = """
        {"total":3,"values":[
          {"@type":"Machine","principalId":5001,"id":"a1b2","name":"8370R","serialNumber":"1RW8370RCKD012345",
           "engineSerialNumber":"RG6135A123456","modelYear":"2023","archived":false,
           "make":{"name":"JOHN DEERE"},"model":{"name":"8370R"},"type":{"name":"Tractor"}},
          {"@type":"Implement","principalId":5003,"id":"c3d4","name":"DB60 planter","serialNumber":"1A0DB60XXKM000111",
           "modelYear":"2021","make":{"name":"JOHN DEERE"},"model":{"name":"DB60"},"type":{"name":"Planter"}},
          {"@type":"Machine","principalId":5009,"name":"Sold tractor","serialNumber":"OLD000","archived":true}
        ]}
        """;

    public const string FieldsPage1 = """
        {"links":[{"rel":"self","uri":"https://sandboxapi.deere.com/platform/organizations/4321/fields"},
                  {"rel":"nextPage","uri":"https://sandboxapi.deere.com/platform/organizations/4321/fields?embed=activeBoundary&pageOffset=1"}],
         "total":2,"values":[
          {"@type":"Field","id":"F1","name":"North 40","archived":false,
           "activeBoundary":{"@type":"Boundary","id":"b-1","name":"2026 boundary","modifiedTime":"2026-10-01T00:00:00.000Z","archived":false,
             "area":{"@type":"MeasurementAsDouble","valueAsDouble":40.0,"unit":"ac"},
             "multipolygons":[{"@type":"Polygon","rings":[
               {"@type":"Ring","id":"r1","type":"exterior","points":[
                 {"@type":"Point","lat":-17.800,"lon":31.000},{"@type":"Point","lat":-17.800,"lon":31.010},
                 {"@type":"Point","lat":-17.790,"lon":31.010},{"@type":"Point","lat":-17.790,"lon":31.000}]},
               {"@type":"Ring","id":"r2","type":"interior","parentId":"r1","points":[
                 {"@type":"Point","lat":-17.796,"lon":31.004},{"@type":"Point","lat":-17.794,"lon":31.004},
                 {"@type":"Point","lat":-17.794,"lon":31.006},{"@type":"Point","lat":-17.796,"lon":31.006}]}]}]}}
        ]}
        """;

    public const string FieldsPage2Body = """
        {"links":[{"rel":"self","uri":"https://sandboxapi.deere.com/platform/organizations/4321/fields?embed=activeBoundary&pageOffset=1"}],
         "total":2,"values":[
          {"@type":"Field","id":"F2","name":"River block",
           "activeBoundary":{"@type":"Boundary","id":"b-2","name":"River","modifiedTime":"2026-10-02T00:00:00.000Z",
             "area":{"valueAsDouble":20.0,"unit":"ha"},
             "multipolygons":[{"rings":[{"id":"r3","type":"exterior","points":[
               {"lat":-17.800,"lon":31.020},{"lat":-17.800,"lon":31.030},{"lat":-17.790,"lon":31.030},
               {"lat":-17.790,"lon":31.020},{"lat":-17.800,"lon":31.020}]}]}]}}
        ]}
        """;

    public const string F1Operations = """
        {"links":[],"total":2,"values":[
          {"@type":"FieldOperation","id":"op-seed-1","fieldOperationType":"seeding","cropName":"CORN_WET",
           "startDate":"2026-11-14T08:00:00.000Z","endDate":"2026-11-14T16:00:00.000Z","modifiedTime":"2026-11-15T00:00:00.000Z",
           "measurementTypes":[{"@type":"SeedingRateResult","measurementName":"SeedingRateResult",
             "area":{"value":40,"unitId":"ac"},
             "averageMaterial":{"value":34000,"unitId":"seeds1ac-1"},"totalMaterial":{"value":1360000,"unitId":"seeds"},
             "varietyTotals":[{"name":"P1197","area":{"value":40,"unitId":"ac"},
               "averageMaterial":{"value":34000,"unitId":"seeds1ac-1"},"totalMaterial":{"value":1360000,"unitId":"seeds"}}]}],
           "fieldOperationMachines":[{"machineId":"5001","vin":"1RW8370RCKD012345","name":"8370R","make":"JOHN DEERE","model":"8370R",
             "adaptMachineType":"Tractor"}],
           "links":[]},
          {"@type":"FieldOperation","id":"op-app-1","fieldOperationType":"application",
           "startDate":"2026-11-20T06:00:00.000Z","endDate":"2026-11-20T09:30:00.000Z","modifiedTime":"2026-11-20T12:00:00.000Z",
           "measurementTypes":[{"@type":"ApplicationRateResult","measurementName":"ApplicationRateResult",
             "area":{"value":40,"unitId":"ac"},
             "applicationProductTotals":[
               {"name":"Water","carrier":true,"totalMaterial":{"value":800,"unitId":"gal"},"averageMaterial":{"value":20,"unitId":"gal1ac-1"}},
               {"name":"Roundup PowerMAX","carrier":false,"totalMaterial":{"value":32,"unitId":"gal"},"averageMaterial":{"value":0.8,"unitId":"gal1ac-1"}}]}],
           "links":[{"rel":"fieldOperationMachines","uri":"https://sandboxapi.deere.com/platform/fieldOperations/op-app-1/fieldOperationMachines"}]}
        ]}
        """;

    public const string SprayerMachines = """
        {"values":[{"machineId":"5002","vin":"N0R4045S000777","name":"R4045","make":"JOHN DEERE","model":"R4045","adaptMachineType":"Sprayer"}]}
        """;

    public const string F2OperationsPage1 = """
        {"links":[{"rel":"nextPage","uri":"https://sandboxapi.deere.com/platform/organizations/4321/fields/F2/fieldOperations?embed=measurementTypes&pageOffset=1"}],
         "total":2,"values":[
          {"@type":"FieldOperation","id":"op-harvest-1","fieldOperationType":"harvest","cropName":"SOYBEANS",
           "startDate":"2026-11-25T10:00:00.000Z","endDate":"2026-11-25T18:00:00.000Z",
           "measurementTypes":[{"measurementName":"HarvestYieldResult","area":{"value":20,"unitId":"ha"},
             "yield":{"value":72,"unitId":"t"},"averageYield":{"value":3.6,"unitId":"t1ha-1"}}],
           "fieldOperationMachines":[{"machineId":"5004","vin":"1H0S780SXKS765432","name":"S780","adaptMachineType":"Combine"}]}
        ]}
        """;

    public const string F2OperationsPage2 = """
        {"links":[],"total":2,"values":[
          {"@type":"FieldOperation","id":"op-till-1","fieldOperationType":"tillage",
           "startDate":"2026-11-27T07:00:00.000Z","endDate":"2026-11-27T12:00:00.000Z",
           "measurementTypes":[{"measurementName":"TillageDepthResult","area":{"value":20,"unitId":"ha"},
             "averageDepth":{"value":15,"unitId":"cm"}}],
           "fieldOperationMachines":[{"machineId":"5001","vin":"1RW8370RCKD012345"}]},
          {"@type":"FieldOperation","id":"op-cart-1","fieldOperationType":"carting","startDate":"2026-11-25T12:00:00.000Z"}
        ]}
        """;

    public const string FleetPage1 = """
        {"Fleet":{"version":"2","snapshotTime":"2026-12-16T10:05:00Z",
          "Links":[{"rel":"Next","href":"https://sandboxaemp.deere.com/Fleet/2"}],
          "Equipment":[{"EquipmentHeader":{"OEMName":"John Deere","Model":"8370R","EquipmentID":"8370R","SerialNumber":"1RW8370RCKD012345","PIN":"1RW8370RCKD012345"},
            "Location":{"datetime":"2026-12-16T10:00:00Z","Latitude":-17.795,"Longitude":31.005},
            "CumulativeOperatingHours":{"datetime":"2026-12-16T10:00:00Z","Hour":1234.5},
            "FuelRemaining":{"datetime":"2026-12-16T10:00:00Z","Percent":62}}]}}
        """;

    public const string FleetPage2 = """
        {"Fleet":{"Links":[],"Equipment":[
          {"EquipmentHeader":{"OEMName":"John Deere","Model":"S780","PIN":"1H0S780SXKS765432"},
           "CumulativeOperatingHours":{"datetime":"2026-12-16T09:00:00Z","Hour":800}}]}}
        """;
}
