using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.GeospatialImport.Apply;
using EdgIQ.MurimiOS.Application.GeospatialImport.Preview;
using EdgIQ.MurimiOS.Domain.TenantMembership;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using GeospatialImportFeature = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportFeature;
using GeospatialImportFormat = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportFormat;
using GeospatialImportJob = global::EdgIQ.MurimiOS.Domain.GeospatialImportJob.GeospatialImportJob;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;

/// <summary>Preview attribute listing and apply-time attribute mapping, on the EF in-memory provider.</summary>
public sealed class GeospatialImportAttributeTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-14T12:00:00Z");
    private readonly Guid tenantId = Guid.NewGuid();
    private readonly Guid farmId = Guid.NewGuid();

    [Fact]
    public async Task Preview_lists_source_crs_file_warnings_and_attribute_samples()
    {
        await using PlatformDbContext db = Database();
        GeospatialImportJob job = await SeedAsync(db, "WGS_1984_UTM_Zone_36S",
            """[{"code":"datum_shift_not_applied","severity":"warning","message":"m"}]""",
            """{"NAME":"North","FIELD_ID":"ZW-001","AREA_HA":12.5}""",
            """{"NAME":"South","FIELD_ID":"ZW-002","AREA_HA":null}""");

        UseCaseResult result = await new PreviewHandler(db, new AllScope())
            .Handle(new PreviewQuery(job.Id), CancellationToken.None);

        using JsonDocument preview = JsonDocument.Parse(result.Accept(new JsonVisitor())!);
        JsonElement root = preview.RootElement;
        Assert.Equal("WGS_1984_UTM_Zone_36S", root.GetProperty("sourceCrs").GetString());
        Assert.Equal("datum_shift_not_applied", root.GetProperty("warnings")[0].GetProperty("code").GetString());
        JsonElement[] attributes = root.GetProperty("attributes").EnumerateArray().ToArray();
        Assert.Equal(["NAME", "FIELD_ID", "AREA_HA"], attributes.Select(value => value.GetProperty("name").GetString()));
        Assert.Equal(["North", "South"], attributes[0].GetProperty("samples").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(["12.5"], attributes[2].GetProperty("samples").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task Apply_maps_attributes_to_field_name_and_external_reference()
    {
        await using PlatformDbContext db = Database();
        GeospatialImportJob job = await SeedAsync(db, null, "[]",
            """{"NAME":"North","FIELD_ID":"ZW-001","OWNER":"ignored"}""",
            """{"NAME":"South","FIELD_ID":"ZW-002"}""");
        Guid[] featureIds = await db.GeospatialImportFeatures.OrderBy(value => value.Ordinal).Select(value => value.Id).ToArrayAsync();
        var request = new ApplyGeospatialImportRequest(
            [
                new(featureIds[0], new DateOnly(2026, 12, 1)),
                new(featureIds[1], new DateOnly(2026, 12, 1), FieldName: "Explicit name wins")
            ],
            new GeospatialAttributeMapping(FieldName: "name", ExternalReference: "field_id"));

        UseCaseResult result = await Apply(db).Handle(new ApplyCommand(job.Id, request), CancellationToken.None);

        Assert.Equal("Ok", result.Accept(new KindVisitor()));
        FarmField[] fields = await db.FarmFields.OrderBy(value => value.ExternalReference).ToArrayAsync();
        Assert.Equal(["North", "Explicit name wins"], fields.Select(value => value.Name));
        Assert.Equal(["ZW-001", "ZW-002"], fields.Select(value => value.ExternalReference));
    }

    [Fact]
    public async Task Apply_without_mapping_keeps_source_names()
    {
        await using PlatformDbContext db = Database();
        GeospatialImportJob job = await SeedAsync(db, null, "[]", """{"NAME":"North","FIELD_ID":"ZW-001"}""");
        Guid featureId = await db.GeospatialImportFeatures.Select(value => value.Id).SingleAsync();

        await Apply(db).Handle(new ApplyCommand(job.Id,
            new ApplyGeospatialImportRequest([new(featureId, new DateOnly(2026, 12, 1))])), CancellationToken.None);

        FarmField field = await db.FarmFields.SingleAsync();
        Assert.Equal("Feature 1", field.Name);
        Assert.Null(field.ExternalReference);
    }

    [Fact]
    public async Task Apply_rejects_an_unknown_attribute_column()
    {
        await using PlatformDbContext db = Database();
        GeospatialImportJob job = await SeedAsync(db, null, "[]", """{"NAME":"North"}""");
        Guid featureId = await db.GeospatialImportFeatures.Select(value => value.Id).SingleAsync();

        UseCaseResult result = await Apply(db).Handle(new ApplyCommand(job.Id, new ApplyGeospatialImportRequest(
            [new(featureId, new DateOnly(2026, 12, 1))], new GeospatialAttributeMapping(ExternalReference: "PARCEL"))),
            CancellationToken.None);

        using JsonDocument error = JsonDocument.Parse(result.Accept(new JsonVisitor())!);
        Assert.Equal("BadRequest", result.Accept(new KindVisitor()));
        Assert.Equal("unknown_attribute", error.RootElement.GetProperty("code").GetString());
        Assert.Empty(db.FarmFields);
    }

    [Fact]
    public void External_reference_is_never_overwritten()
    {
        var field = new FarmField(Guid.NewGuid(), farmId, "North");

        Assert.True(field.TryAssignExternalReference(" ZW-001 "));
        Assert.False(field.TryAssignExternalReference("ZW-999"));
        Assert.Equal("ZW-001", field.ExternalReference);
    }

    private async Task<GeospatialImportJob> SeedAsync(PlatformDbContext db, string? sourceCrs, string warnings,
        params string[] properties)
    {
        var job = new GeospatialImportJob(Guid.NewGuid(), farmId, GeospatialImportFormat.Shapefile, "fields.zip",
            "application/zip", 100, new string('b', 64), "tenant/imports/job", "geo-import-v2");
        job.DescribeSource(sourceCrs, warnings);
        db.GeospatialImportJobs.Add(job);
        for (int index = 0; index < properties.Length; index++)
            db.GeospatialImportFeatures.Add(new GeospatialImportFeature(Guid.NewGuid(), job.Id, index + 1,
                $"Feature {index + 1}", Square(index), properties[index], "[]", true));
        job.CompleteValidation(properties.Length, properties.Length, 0, 0, Now);
        await db.SaveChangesAsync();
        return job;
    }

    private ApplyHandler Apply(PlatformDbContext db) =>
        new(db, new AllScope(), new Tenant(tenantId), new Actor(), new FixedClock());

    private PlatformDbContext Database() => new(
        new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options,
        new Tenant(tenantId));

    private static MultiPolygon Square(int index)
    {
        GeometryFactory factory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
        double x = 31 + index * 0.02;
        return factory.CreateMultiPolygon([factory.CreatePolygon([
            new Coordinate(x, -18), new Coordinate(x, -17.99), new Coordinate(x + 0.01, -17.99),
            new Coordinate(x + 0.01, -18), new Coordinate(x, -18)])]);
    }

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class AllScope : IOrganisationScopeAccess
    {
        public Task<ResolvedOrganisationScope> ResolveAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ResolvedOrganisationScope(null, null, null, null));
        public Task<bool> CanAccessFarmAsync(Guid farmId, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class Actor : IRequestActorContext
    {
        public bool IsResolved => true;
        public string Subject => "oidc|importer";
        public Guid? MembershipId => null;
        public Guid? ScopeOrganisationNodeId => null;
        public TenantRole Role => TenantRole.FarmManager;
        public IReadOnlySet<string> Permissions => new HashSet<string>();
        public bool HasPermission(string permission) => true;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class JsonVisitor : IUseCaseResultVisitor<string?>
    {
        public string? Visit<T>(ValueResult<T> result) => JsonSerializer.Serialize(result.Value,
            result.JsonOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web));
        public string? Visit(ContentResult result) => null;
    }

    private sealed class KindVisitor : IUseCaseResultVisitor<string>
    {
        public string Visit<T>(ValueResult<T> result) => result.Kind;
        public string Visit(ContentResult result) => result.Kind;
    }
}
