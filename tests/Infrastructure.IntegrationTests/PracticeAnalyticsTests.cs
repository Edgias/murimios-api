using System.Net;
using System.Security.Claims;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Analytics.PracticeComparison;
using EdgIQ.MurimiOS.Application.Production.ListCropZonePractices;
using EdgIQ.MurimiOS.Application.Production.TagCropZonePractice;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Analytics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using AnalyticsFact = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsFact;
using AnalyticsPracticeDimension = global::EdgIQ.MurimiOS.Domain.AnalyticsDimensionSnapshot.AnalyticsPracticeDimension;
using AnalyticsProjectionRun = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsProjectionRun;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using CropZonePractice = global::EdgIQ.MurimiOS.Domain.ManagementPractice.CropZonePractice;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using FieldBoundaryVersion = global::EdgIQ.MurimiOS.Domain.FarmField.FieldBoundaryVersion;
using FieldOperationRecord = global::EdgIQ.MurimiOS.Domain.FieldOperationRecord.FieldOperationRecord;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;
using PracticeDefinition = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeDefinition;
using PracticeDerivation = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeDerivation;
using PracticeEvidenceSource = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeEvidenceSource;
using PracticeSuggestion = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeSuggestion;
using PracticeTagSource = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTagSource;
using PracticeTaxonomy = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTaxonomy;
using TenantRole = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantRole;

public sealed class PracticeAnalyticsTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-08-31T08:00:00Z");
    private static readonly DateOnly From = new(2026, 1, 1);
    private static readonly DateOnly To = new(2026, 8, 31);
    private const string Metric = "operations.completion.percent";

    [Fact]
    public void Starter_taxonomy_is_versioned_and_covers_the_required_categories()
    {
        Assert.Equal("murimios-practices-v1", PracticeTaxonomy.Version);
        foreach (string category in new[] { "tillage", "irrigation", "establishment", "crop_protection" })
        {
            Assert.Contains(PracticeTaxonomy.StarterPractices, x => x.Category == category);
        }

        Assert.Equal(
            PracticeTaxonomy.StarterPractices.Count,
            PracticeTaxonomy.StarterPractices.Select(x => (x.Category, x.Code)).Distinct().Count());
    }

    [Fact]
    public void Tenant_codes_are_normalised_and_cannot_shadow_starter_or_reserved_codes()
    {
        var custom = new PracticeDefinition(Guid.NewGuid(), " Planting_Window ", "EARLY", "Early planting", null, "agronomist", Now);

        Assert.Equal("planting_window", custom.Category);
        Assert.Equal("early", custom.Code);
        Assert.Throws<ArgumentException>(() => new PracticeDefinition(Guid.NewGuid(), "tillage", "no_till", "Mine", null, "a", Now));
        Assert.Throws<ArgumentException>(() => new PracticeDefinition(Guid.NewGuid(), "tillage", "unspecified", "Mine", null, "a", Now));
        Assert.Throws<ArgumentException>(() => new PracticeDefinition(Guid.NewGuid(), "tillage", "no-till", "Mine", null, "a", Now));
    }

    [Fact]
    public void Derivation_is_deterministic_and_prefers_the_more_specific_tillage_rule()
    {
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        PracticeEvidenceSource[] sources =
        [
            new("field_operation", first, "No-till disc drill"),
            new("work_order", second, "Drip irrigation set-up")
        ];

        IReadOnlyList<PracticeSuggestion> suggestions = PracticeDerivation.Suggest(sources);
        IReadOnlyList<PracticeSuggestion> reversed = PracticeDerivation.Suggest(sources.Reverse());

        Assert.Equal("no_till", suggestions.Single(x => x.Category == "tillage").SuggestedCode);
        Assert.Equal("drip", suggestions.Single(x => x.Category == "irrigation").SuggestedCode);
        Assert.DoesNotContain(suggestions, x => x.Category == "establishment");
        Assert.Equal(
            suggestions.Select(x => (x.Category, x.SuggestedCode)),
            reversed.Select(x => (x.Category, x.SuggestedCode)));
    }

    [Fact]
    public void Conflicting_operations_are_ambiguous_and_rain_fed_is_never_guessed()
    {
        IReadOnlyList<PracticeSuggestion> suggestions = PracticeDerivation.Suggest(
        [
            new("field_operation", Guid.NewGuid(), "Ploughing"),
            new("field_operation", Guid.NewGuid(), "Strip till pass"),
            new("field_operation", Guid.NewGuid(), "Planting")
        ]);

        PracticeSuggestion tillage = Assert.Single(suggestions);
        Assert.True(tillage.IsAmbiguous);
        Assert.Equal(["conventional", "strip_till"], tillage.Candidates.Select(x => x.Code));
        Assert.DoesNotContain(suggestions, x => x.Category == "irrigation");
    }

    [Fact]
    public async Task Projection_captures_practices_and_untagged_zones_compare_as_unspecified()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 2);
        db.CropZonePractices.Add(Tag(seed, seed.ZoneIds[0], "tillage", "no_till"));
        await db.SaveChangesAsync();

        AnalyticsProjectionRun run = await ProjectAsync(db, seed.FarmId);

        Assert.Equal(PracticeTaxonomy.Version, run.PracticeTaxonomyVersion);
        AnalyticsPracticeDimension dimension = Assert.Single(await db.AnalyticsPracticeDimensions.ToArrayAsync());
        Assert.Equal((seed.ZoneIds[0], "tillage", "no_till"), (dimension.CropZoneId, dimension.Category, dimension.PracticeCode));

        PracticeComparisonResponse response = await CompareAsync(db, Unrestricted(), "tillage");

        Assert.Equal(0, response.ExcludedFactsWithoutPracticeDimension);
        Assert.Equal(2, response.Groups.Length);
        PracticeComparisonGroup noTill = response.Groups.Single(x => x.PracticeCode == "no_till");
        PracticeComparisonGroup unspecified = response.Groups.Single(x => x.IsUnspecified);
        Assert.Equal("No-till", noTill.PracticeName);
        Assert.Equal((1, 1), (noTill.CropZones, noTill.Observations));
        Assert.Equal(PracticeTaxonomy.Unspecified, unspecified.PracticeCode);
        Assert.Equal(1, unspecified.CropZones);
    }

    [Fact]
    public async Task Groups_below_the_minimum_crop_zones_are_flagged_low_sample_not_hidden()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 3);
        db.CropZonePractices.Add(Tag(seed, seed.ZoneIds[0], "irrigation", "drip"));
        db.CropZonePractices.Add(Tag(seed, seed.ZoneIds[1], "irrigation", "drip"));
        await db.SaveChangesAsync();
        await ProjectAsync(db, seed.FarmId);

        PracticeComparisonResponse configured = await CompareAsync(db, Unrestricted(), "irrigation",
            options: new PracticeComparisonOptions { MinimumCropZones = 2 });
        PracticeComparisonResponse overridden = await CompareAsync(db, Unrestricted(), "irrigation", minimumCropZones: 1);

        Assert.Equal(2, configured.MinimumCropZones);
        Assert.False(configured.Groups.Single(x => x.PracticeCode == "drip").LowSample);
        Assert.True(configured.Groups.Single(x => x.IsUnspecified).LowSample);
        Assert.Equal("drip", configured.Groups[0].PracticeCode);
        Assert.All(overridden.Groups, x => Assert.False(x.LowSample));
    }

    [Fact]
    public async Task Facts_from_runs_without_practice_dimension_are_counted_but_left_out()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 1);
        var legacy = new AnalyticsProjectionRun(Guid.NewGuid(), seed.FarmId, From, To, "USD", "legacy-v1", Now, "analyst");
        legacy.Start(Now);
        AnalyticsFact[] facts = await new AnalyticsProjectionEngine().BuildFactsAsync(legacy, db, default);
        legacy.Succeed(Now, facts.Length, 50);
        db.AnalyticsProjectionRuns.Add(legacy);
        db.AnalyticsFacts.AddRange(facts);
        await db.SaveChangesAsync();

        PracticeComparisonResponse response = await CompareAsync(db, Unrestricted(), "tillage");

        Assert.Empty(response.Groups);
        Assert.Equal(1, response.ExcludedFactsWithoutPracticeDimension);
    }

    [Fact]
    public async Task Retagging_after_a_projection_does_not_change_what_that_run_reported()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 1);
        CropZonePractice tag = Tag(seed, seed.ZoneIds[0], "tillage", "conventional");
        db.CropZonePractices.Add(tag);
        await db.SaveChangesAsync();
        await ProjectAsync(db, seed.FarmId);

        tag.Retag("no_till", PracticeTagSource.Explicit, "agronomist", Now.AddDays(1), null);
        await db.SaveChangesAsync();
        PracticeComparisonResponse response = await CompareAsync(db, Unrestricted(), "tillage");

        Assert.Equal("conventional", Assert.Single(response.Groups).PracticeCode);
    }

    [Fact]
    public async Task A_user_restricted_to_one_farm_never_sees_another_farms_facts()
    {
        await using PlatformDbContext db = Database();
        Seed allowed = await SeedAsync(db, zones: 1);
        Seed other = await SeedAsync(db, zones: 2);
        db.CropZonePractices.Add(Tag(other, other.ZoneIds[0], "tillage", "no_till"));
        await db.SaveChangesAsync();
        await ProjectAsync(db, allowed.FarmId);
        await ProjectAsync(db, other.FarmId);
        var scope = new Scope(new(Guid.NewGuid(), "root", new HashSet<Guid> { allowed.FarmId }, new HashSet<Guid>()));

        PracticeComparisonResponse response = await CompareAsync(db, scope, "tillage");
        UseCaseResult otherFarm = await Handler(db, scope).Handle(
            new PracticeComparisonQuery(Metric, "tillage", From, To, other.FarmId, null, null), default);

        PracticeComparisonGroup group = Assert.Single(response.Groups);
        Assert.True(group.IsUnspecified);
        Assert.Equal(1, group.CropZones);
        Assert.Equal("NotFound", Kind(otherFarm));
    }

    [Fact]
    public async Task Crop_filter_and_tenant_codes_are_applied()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 2, crops: ["Maize", "Soybean"]);
        db.PracticeDefinitions.Add(new PracticeDefinition(Guid.NewGuid(), "planting_window", "early", "Early window", null, "a", Now));
        db.CropZonePractices.Add(Tag(seed, seed.ZoneIds[0], "planting_window", "early"));
        db.CropZonePractices.Add(Tag(seed, seed.ZoneIds[1], "planting_window", "early"));
        await db.SaveChangesAsync();
        await ProjectAsync(db, seed.FarmId);

        PracticeComparisonResponse response = await CompareAsync(db, Unrestricted(), "planting_window", crop: "maize");

        PracticeComparisonGroup group = Assert.Single(response.Groups);
        Assert.Equal(("early", "Early window", 1), (group.PracticeCode, group.PracticeName, group.CropZones));
    }

    [Fact]
    public async Task Tagging_validates_codes_and_only_accepts_a_current_suggestion()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 1);
        Guid zoneId = seed.ZoneIds[0];
        db.FieldOperations.Add(new FieldOperationRecord(Guid.NewGuid(), seed.FieldId, seed.BoundaryId, "Centre pivot irrigation",
            Now, Now, Guid.NewGuid(), null, zoneId));
        await db.SaveChangesAsync();
        TagCropZonePracticeHandler tagger = Tagger(db);

        UseCaseResult unknown = await tagger.Handle(new TagCropZonePracticeCommand(zoneId, "tillage",
            new TagCropZonePracticeRequest("hand_hoe", null)), default);
        UseCaseResult mismatch = await tagger.Handle(new TagCropZonePracticeCommand(zoneId, "irrigation",
            new TagCropZonePracticeRequest("drip", null, AcceptSuggestion: true)), default);
        UseCaseResult accepted = await tagger.Handle(new TagCropZonePracticeCommand(zoneId, "Irrigation",
            new TagCropZonePracticeRequest("centre_pivot", "From the pivot log", AcceptSuggestion: true)), default);
        UseCaseResult listed = await new ListCropZonePracticesHandler(db, Unrestricted())
            .Handle(new ListCropZonePracticesQuery(zoneId), default);

        Assert.Equal("BadRequest", Kind(unknown));
        Assert.Equal("BadRequest", Kind(mismatch));
        var tag = Assert.IsType<ValueResult<CropZonePracticeResponse>>(accepted).Value!;
        Assert.Equal(("irrigation", "centre_pivot", PracticeTagSource.AcceptedSuggestion), (tag.Category, tag.PracticeCode, tag.Source));
        var list = Assert.IsType<ValueResult<CropZonePracticesResponse>>(listed).Value!;
        Assert.Single(list.Practices);
        PracticeSuggestionResponse suggestion = Assert.Single(list.Suggestions);
        Assert.Equal(("centre_pivot", "centre_pivot"), (suggestion.SuggestedCode, suggestion.TaggedCode));
        Assert.Single(await db.AuditEvents.Where(x => x.Action == "PracticeTagged").ToArrayAsync());
    }

    [Fact]
    public async Task Tagging_a_crop_zone_outside_the_users_scope_returns_not_found()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 1);
        var scope = new Scope(new(Guid.NewGuid(), "root", new HashSet<Guid> { Guid.NewGuid() }, new HashSet<Guid>()));
        var handler = new TagCropZonePracticeHandler(db, scope, new Tenant(TenantId), new Actor(), TimeProvider.System,
            new UseCaseContext(new User(), new Metadata()));

        UseCaseResult result = await handler.Handle(new TagCropZonePracticeCommand(seed.ZoneIds[0], "tillage",
            new TagCropZonePracticeRequest("no_till", null)), default);

        Assert.Equal("NotFound", Kind(result));
        Assert.Empty(await db.CropZonePractices.ToArrayAsync());
    }

    [Fact]
    public async Task Practice_dimensions_are_append_only_in_application_persistence()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db, zones: 1);
        db.CropZonePractices.Add(Tag(seed, seed.ZoneIds[0], "tillage", "no_till"));
        await db.SaveChangesAsync();
        await ProjectAsync(db, seed.FarmId);

        db.AnalyticsPracticeDimensions.Remove(await db.AnalyticsPracticeDimensions.SingleAsync());

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    private static async Task<AnalyticsProjectionRun> ProjectAsync(PlatformDbContext db, Guid farmId)
    {
        var engine = new AnalyticsProjectionEngine();
        var run = new AnalyticsProjectionRun(Guid.NewGuid(), farmId, From, To, "USD", "practice-v1", Now, "analyst");
        run.Start(Now);
        AnalyticsFact[] facts = await engine.BuildFactsAsync(run, db, default);
        AnalyticsPracticeDimension[] practices = await engine.BuildPracticeDimensionsAsync(run, facts, db, default);
        run.Succeed(Now, facts.Length, 50);
        db.AnalyticsProjectionRuns.Add(run);
        db.AnalyticsFacts.AddRange(facts);
        db.AnalyticsPracticeDimensions.AddRange(practices);
        await db.SaveChangesAsync();
        return run;
    }

    private static async Task<PracticeComparisonResponse> CompareAsync(PlatformDbContext db, IOrganisationScopeAccess scope,
        string category, string? crop = null, int? minimumCropZones = null, PracticeComparisonOptions? options = null)
    {
        UseCaseResult result = await Handler(db, scope, options).Handle(
            new PracticeComparisonQuery(Metric, category, From, To, null, crop, minimumCropZones), default);
        return Assert.IsType<ValueResult<PracticeComparisonResponse>>(result).Value!;
    }

    private static PracticeComparisonHandler Handler(PlatformDbContext db, IOrganisationScopeAccess scope,
        PracticeComparisonOptions? options = null) =>
        new(db, scope, Options.Create(options ?? new PracticeComparisonOptions()));

    private static TagCropZonePracticeHandler Tagger(PlatformDbContext db) =>
        new(db, Unrestricted(), new Tenant(TenantId), new Actor(), TimeProvider.System,
            new UseCaseContext(new User(), new Metadata()));

    private static CropZonePractice Tag(Seed seed, Guid zoneId, string category, string code) =>
        new(Guid.NewGuid(), seed.FarmId, zoneId, category, code, PracticeTagSource.Explicit, "agronomist", Now, null);

    private static async Task<Seed> SeedAsync(PlatformDbContext db, int zones, string[]? crops = null)
    {
        Guid farmId = Guid.NewGuid(), fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid(), seasonId = Guid.NewGuid();
        var factory = new GeometryFactory(new PrecisionModel(), 4326);
        MultiPolygon boundary = factory.CreateMultiPolygon([factory.CreatePolygon([new(31.01, -17.81), new(31.03, -17.81),
            new(31.03, -17.79), new(31.01, -17.79), new(31.01, -17.81)])]);
        db.Farms.Add(new Farm(farmId, Guid.NewGuid(), "Practice farm", $"P{farmId:N}"[..10], "ZW", "Africa/Harare"));
        db.FarmFields.Add(new FarmField(fieldId, farmId, "Block A"));
        db.FieldBoundaryVersions.Add(new FieldBoundaryVersion(boundaryId, fieldId, boundary, new DateOnly(2026, 1, 1), "test"));
        db.GrowingSeasons.Add(new GrowingSeason(seasonId, farmId, "Summer 2026", new DateOnly(2026, 1, 1),
            new DateOnly(2026, 6, 30), GrowingSeasonStatus.Active));
        Guid[] zoneIds = Enumerable.Range(0, zones).Select(_ => Guid.NewGuid()).ToArray();
        for (int index = 0; index < zones; index++)
        {
            db.CropZones.Add(new CropZone(zoneIds[index], seasonId, fieldId, boundaryId, $"Zone {index}",
                crops?[index] ?? "Maize", null, boundary));
        }

        await db.SaveChangesAsync();
        return new Seed(farmId, fieldId, boundaryId, zoneIds);
    }

    private static PlatformDbContext Database() => new(
        new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options,
        new Tenant(TenantId));

    private static Scope Unrestricted() => new(new(null, null, null, null));

    private static string Kind(UseCaseResult result) => result.Accept(new KindVisitor());

    private sealed record Seed(Guid FarmId, Guid FieldId, Guid BoundaryId, Guid[] ZoneIds);

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class Scope(ResolvedOrganisationScope scope) : IOrganisationScopeAccess
    {
        public Task<ResolvedOrganisationScope> ResolveAsync(CancellationToken cancellationToken) => Task.FromResult(scope);
        public Task<bool> CanAccessFarmAsync(Guid farmId, CancellationToken cancellationToken) => Task.FromResult(scope.AllowsFarm(farmId));
    }

    private sealed class Actor : IRequestActorContext
    {
        public bool IsResolved => true;
        public string Subject => "agronomist@example.test";
        public Guid? MembershipId => null;
        public Guid? ScopeOrganisationNodeId => null;
        public TenantRole Role => TenantRole.Owner;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public bool HasPermission(string permission) => true;
    }

    private sealed class User : ICurrentUser
    {
        public ClaimsPrincipal Principal { get; } = new(new ClaimsIdentity());
        public string CorrelationId => "test";
        public IPAddress? RemoteAddress => null;
        public string Method => "PUT";
        public string Path => "/api/v1/crop-zones";
        public string Header(string name) => string.Empty;
        public IReadOnlyList<string> HeaderValues(string name) => [];
    }

    private sealed class Metadata : IResponseMetadata
    {
        private readonly Dictionary<string, string?> values = [];
        public string? this[string name] { get => values.GetValueOrDefault(name); set => values[name] = value; }
    }

    private sealed class KindVisitor : IUseCaseResultVisitor<string>
    {
        public string Visit<T>(ValueResult<T> result) => result.Kind;
        public string Visit(ContentResult result) => result.Kind;
    }
}
