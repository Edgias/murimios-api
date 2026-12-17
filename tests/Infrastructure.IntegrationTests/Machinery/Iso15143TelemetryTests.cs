using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;
using EdgIQ.MurimiOS.Infrastructure.Integrations.Machinery;
using EdgIQ.MurimiOS.Infrastructure.IntegrationTests.Cnh;
using EdgIQ.MurimiOS.Infrastructure.IntegrationTests.JohnDeere;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests.Machinery;

/// <summary>
/// Task 21: the one ISO 15143-3 (AEMP 2.0) telemetry mapping shared by the John Deere (JSON) and CNH FieldOps (XML)
/// connectors.
/// </summary>
public sealed class Iso15143TelemetryTests
{
    private const string Xml = """
        <?xml version="1.0" encoding="utf-8"?>
        <Fleet xmlns="http://standards.iso.org/iso/15143/-3" version="1" snapshotTime="2026-12-16T10:05:00Z">
          <Links><rel>self</rel><href>https://stg.api-data.cnh.com/v1/Fleet/1</href></Links>
          <Links><rel>next</rel><href>https://stg.api-data.cnh.com/v1/Fleet/2</href></Links>
          <Equipment>
            <EquipmentHeader><OEMName>CASE IH</OEMName><Model>Magnum 380</Model><EquipmentID>DW744KXKBE641036</EquipmentID>
              <SerialNumber>1DW744KXKBE641036</SerialNumber><VIN>1DW744KXKBE641036</VIN></EquipmentHeader>
            <Location datetime="2026-12-16T09:58:00Z"><latitude>-17.795</latitude><longitude>31.005</longitude><altitude>1490</altitude></Location>
            <CumulativeOperatingHours datetime="2026-12-16T10:00:00Z"><Hour>405.3</Hour></CumulativeOperatingHours>
            <FuelRemaining datetime="2026-12-16T09:59:00Z"><Percent>56.3</Percent></FuelRemaining>
          </Equipment>
        </Fleet>
        """;

    private const string Json = """
        {"Fleet":{"version":"1","snapshotTime":"2026-12-16T10:05:00Z",
          "Links":[{"rel":"Next","href":"https://stg.api-data.cnh.com/v1/Fleet/2"}],
          "Equipment":[{"EquipmentHeader":{"OEMName":"CASE IH","Model":"Magnum 380","EquipmentID":"DW744KXKBE641036",
              "SerialNumber":"1DW744KXKBE641036","VIN":"1DW744KXKBE641036"},
            "Location":{"datetime":"2026-12-16T09:58:00Z","Latitude":-17.795,"Longitude":31.005},
            "CumulativeOperatingHours":{"datetime":"2026-12-16T10:00:00Z","Hour":405.3},
            "FuelRemaining":{"datetime":"2026-12-16T09:59:00Z","Percent":56.3}}]}}
        """;

    [Fact]
    public void Xml_and_json_snapshots_map_to_the_same_telemetry()
    {
        Iso15143FleetPage xml = Iso15143FleetReader.Read(Xml);
        Iso15143FleetPage json = Iso15143FleetReader.Read(Json);
        Assert.Equal("https://stg.api-data.cnh.com/v1/Fleet/2", xml.NextHref);
        Assert.Equal(xml.NextHref, json.NextHref);

        ProviderRecord fromXml = Iso15143TelemetryMapper.ToRecord(Assert.Single(xml.Equipment))!;
        ProviderRecord fromJson = Iso15143TelemetryMapper.ToRecord(Assert.Single(json.Equipment))!;
        Assert.Equal(fromJson.Normalized, fromXml.Normalized);
        Assert.Equal("aemp:1DW744KXKBE641036:20261216T100000Z", fromXml.ExternalRecordId);
        Assert.Equal(fromJson.ExternalRecordId, fromXml.ExternalRecordId);
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero), fromXml.ObservedAt);
        var telemetry = Assert.IsType<ProviderMachineTelemetryValue>(fromXml.Normalized);
        Assert.Equal(("1DW744KXKBE641036", 405.3m, 56.3m, -17.795, 31.005, "reported"),
            (telemetry.SerialNumber, telemetry.EngineHours!.Value, telemetry.FuelLevelPercent!.Value, telemetry.Latitude!.Value, telemetry.Longitude!.Value, telemetry.State));
        using JsonDocument payload = JsonDocument.Parse(fromXml.PayloadJson);
        Assert.Equal("CASE IH", payload.RootElement.GetProperty("OemName").GetString());
    }

    [Fact]
    public void Out_of_range_readings_are_dropped_and_entries_without_a_time_or_identity_are_skipped()
    {
        string bad = Json.Replace("\"Latitude\":-17.795", "\"Latitude\":-117.795").Replace("\"Hour\":405.3", "\"Hour\":-1").Replace("\"Percent\":56.3", "\"Percent\":156");
        var telemetry = (ProviderMachineTelemetryValue)Iso15143TelemetryMapper.ToRecord(Iso15143FleetReader.Read(bad).Equipment[0])!.Normalized;
        Assert.Equal((null, null, null, null), (telemetry.Latitude, telemetry.Longitude, telemetry.EngineHours, telemetry.FuelLevelPercent));

        Assert.Null(Iso15143TelemetryMapper.ToRecord(Iso15143FleetReader.Read("""{"Equipment":[{"EquipmentHeader":{"VIN":"X1"}}]}""").Equipment[0]));
        Assert.Null(Iso15143TelemetryMapper.ToRecord(Iso15143FleetReader.Read(
            """{"Equipment":[{"Location":{"datetime":"2026-12-16T09:58:00Z","Latitude":1,"Longitude":2}}]}""").Equipment[0]));
    }

    [Fact]
    public void A_provider_equipment_id_is_carried_when_the_connector_links_by_it()
    {
        ProviderRecord record = Iso15143TelemetryMapper.ToRecord(Iso15143FleetReader.Read(Xml).Equipment[0], "1DW744KXKBE641036")!;
        Assert.Equal("1DW744KXKBE641036", ((ProviderMachineTelemetryValue)record.Normalized).ExternalEquipmentId);
    }

    [Fact]
    public void Xml_with_a_dtd_is_refused()
    {
        string hostile = """<?xml version="1.0"?><!DOCTYPE Fleet [<!ENTITY x SYSTEM "file:///etc/passwd">]><Fleet><Equipment/></Fleet>""";
        Assert.Equal("iso15143_snapshot_invalid", Assert.Throws<ProviderAdapterException>(() => Iso15143FleetReader.Read(hostile)).Code);
    }

    [Fact]
    public void Both_connectors_use_the_shared_mapper()
    {
        using JsonDocument deere = JsonDocument.Parse(JohnDeereFixtures.FleetPage1);
        JsonElement entry = deere.RootElement.GetProperty("Fleet").GetProperty("Equipment")[0];
        Assert.Equal(Iso15143TelemetryMapper.ToRecord(Iso15143FleetReader.Equipment(entry)!), JohnDeereMapping.Telemetry(entry));

        Iso15143FleetPage cnh = Iso15143FleetReader.Read(CnhFixtures.FleetPage1);
        Assert.Equal(2, cnh.Equipment.Count);
        Assert.All(cnh.Equipment, x => Assert.NotNull(Iso15143TelemetryMapper.ToRecord(x)));
    }
}
