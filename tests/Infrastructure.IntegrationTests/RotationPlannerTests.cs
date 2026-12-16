using System.Net;
using System.Security.Claims;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Rotation;
using EdgIQ.MurimiOS.Application.CropPlanning.ApproveRotationPlan;
using EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationPlan;
using EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRevision;
using EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRule;
using EdgIQ.MurimiOS.Application.CropPlanning.EvaluateRotationPlan;
using EdgIQ.MurimiOS.Application.CropPlanning.GetRotation;
using EdgIQ.MurimiOS.Application.CropPlanning.ListRotationPlans;
using EdgIQ.MurimiOS.Application.CropPlanning.ListRotationRules;
using EdgIQ.MurimiOS.Application.CropPlanning.ReplaceRotationDraft;
using EdgIQ.MurimiOS.Application.CropPlanning.RetireRotationRule;
using EdgIQ.MurimiOS.Application.CropPlanning.ReviseRotationRule;
using EdgIQ.MurimiOS.Application.CropPlanning.Submit;
using EdgIQ.MurimiOS.Domain.RotationPlan;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using CropPlan = global::EdgIQ.MurimiOS.Domain.CropPlan.CropPlan;
using CropPlanAllocation = global::EdgIQ.MurimiOS.Domain.CropPlan.CropPlanAllocation;
using CropPlanResourceBudget = global::EdgIQ.MurimiOS.Domain.CropPlan.CropPlanResourceBudget;
using CropPlanStatus = global::EdgIQ.MurimiOS.Domain.CropPlan.CropPlanStatus;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using FieldBoundaryVersion = global::EdgIQ.MurimiOS.Domain.FarmField.FieldBoundaryVersion;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using PlannedCropOperation = global::EdgIQ.MurimiOS.Domain.CropPlan.PlannedCropOperation;
using PlannedResourceType = global::EdgIQ.MurimiOS.Domain.CropPlan.PlannedResourceType;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;
using ReferenceCatalogue = global::EdgIQ.MurimiOS.Domain.ReferenceCatalogue.ReferenceCatalogue;
using ReferenceCatalogueItem = global::EdgIQ.MurimiOS.Domain.ReferenceCatalogue.ReferenceCatalogueItem;
using TenantRole = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantRole;

public sealed class RotationPlannerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-16T08:00:00Z");

    [Fact]
    public async Task Rules_are_versioned_and_retired_without_losing_history()
    {
        await using PlatformDbContext db = Database();
        RotationRuleResponse created = Value<RotationRuleResponse>(await new CreateRotationRuleHandler(db, new Actor(), new Tenant(TenantId),
            Clock(), Context()).Handle(new CreateRotationRuleCommand(new CreateRotationRuleRequest(null, "Maize limit",
                RotationRuleKind.MaximumConsecutiveSeasons, RotationRuleSeverity.Warning, RotationSubjectType.Crop, "Maize",
                null, null, 2, null)), default));

        RotationRuleResponse revised = Value<RotationRuleResponse>(await new ReviseRotationRuleHandler(db, new Actor(), new Tenant(TenantId),
            Clock(), Context()).Handle(new ReviseRotationRuleCommand(created.RuleId, new ReviseRotationRuleRequest("Maize limit",
                RotationRuleKind.MaximumConsecutiveSeasons, RotationRuleSeverity.Blocking, RotationSubjectType.Crop, "Maize",
                null, null, 1, "Tightened after rootworm")), default));

        Assert.Equal(2, revised.Version);
        RotationRuleResponse[] active = Value<RotationRuleResponse[]>(await new ListRotationRulesHandler(db).Handle(new ListRotationRulesQuery(false), default));
        Assert.Equal(revised.Id, Assert.Single(active).Id);
        RotationRuleResponse[] all = Value<RotationRuleResponse[]>(await new ListRotationRulesHandler(db).Handle(new ListRotationRulesQuery(true), default));
        Assert.Equal([RotationRuleStatus.Active, RotationRuleStatus.Superseded], all.Select(x => x.Status));

        Assert.Equal("Ok", Kind(await new RetireRotationRuleHandler(db, new Actor(), new Tenant(TenantId), Clock(), Context())
            .Handle(new RetireRotationRuleCommand(created.RuleId), default)));
        Assert.Empty(Value<RotationRuleResponse[]>(await new ListRotationRulesHandler(db).Handle(new ListRotationRulesQuery(false), default)));
        Assert.Equal("Conflict", Kind(await new ReviseRotationRuleHandler(db, new Actor(), new Tenant(TenantId), Clock(), Context())
            .Handle(new ReviseRotationRuleCommand(created.RuleId, new ReviseRotationRuleRequest("x", RotationRuleKind.RequiredBreak,
                RotationRuleSeverity.Warning, RotationSubjectType.Crop, "Maize", null, null, null, null)), default)));
        Assert.Equal("BadRequest", Kind(await new CreateRotationRuleHandler(db, new Actor(), new Tenant(TenantId), Clock(), Context())
            .Handle(new CreateRotationRuleCommand(new CreateRotationRuleRequest(null, "Bad", RotationRuleKind.MinimumReturnInterval,
                RotationRuleSeverity.Warning, RotationSubjectType.Family, "brassica", null, null, null, null)), default)));
    }

    [Fact]
    public async Task Rotation_plan_lifecycle_blocks_approval_until_the_violation_is_fixed()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db);
        await AddRuleAsync(db, RotationRuleKind.MinimumReturnInterval, RotationRuleSeverity.Blocking, RotationSubjectType.Family, "brassica", seasons: 3);
        await AddRuleAsync(db, RotationRuleKind.MaximumConsecutiveSeasons, RotationRuleSeverity.Warning, RotationSubjectType.Crop, "Maize", seasons: 1);

        // History: season 0 approved plan grew Maize, season 1 crop zone grew Cabbage.
        RotationPlanDetailResponse plan = Value<RotationPlanDetailResponse>(await new CreateRotationPlanHandler(db, Scope(), new Actor(),
            new Tenant(TenantId), Clock(), Context()).Handle(new CreateRotationPlanCommand(seed.FarmId, new CreateRotationPlanRequest(null,
                "North block rotation", [Entry(seed, 2, "Rape"), Entry(seed, 3, "Maize")])), default));
        Assert.Equal(RotationPlanStatus.Draft, plan.Plan.Status);
        Assert.Equal(2, plan.Plan.SeasonCount);

        RotationEvaluationResponse evaluation = Value<RotationEvaluationResponse>(await new EvaluateRotationPlanHandler(db, Scope(), Clock())
            .Handle(new EvaluateRotationPlanQuery(plan.Plan.Id), default));
        RotationViolationResponse blocking = Assert.Single(evaluation.Violations);
        Assert.True(evaluation.HasBlockingViolations);
        Assert.Equal(seed.FieldId, blocking.FieldId);
        Assert.Equal(["Cabbage", "Rape"], blocking.Seasons.Select(x => x.Crop));
        Assert.Equal([seed.SeasonIds[1], seed.SeasonIds[2]], blocking.Seasons.Select(x => x.SeasonId));

        UseCaseResult refused = await Approver(db).Handle(new ApproveRotationPlanCommand(plan.Plan.Id), default);
        Assert.Equal("Conflict", Kind(refused));
        Assert.Contains("rotation_rules_blocking", Json(refused));
        Assert.Equal(RotationPlanStatus.Draft, (await db.RotationPlans.SingleAsync()).Status);

        Assert.Equal("Ok", Kind(await new ReplaceRotationDraftHandler(db, Scope(), new Actor(), new Tenant(TenantId), Clock(), Context())
            .Handle(new ReplaceRotationDraftCommand(plan.Plan.Id, new ReplaceRotationDraftRequest(null,
                [Entry(seed, 2, "Maize"), Entry(seed, 3, "Maize"), Entry(seed, 4, "Rape")])), default)));

        RotationPlanApprovalResponse approved = Value<RotationPlanApprovalResponse>(await Approver(db).Handle(new ApproveRotationPlanCommand(plan.Plan.Id), default));
        Assert.Equal(RotationPlanStatus.Approved, approved.Plan.Status);
        Assert.Equal(1, approved.Evaluation.WarningCount);
        Assert.Equal(1, await db.OutboxMessages.CountAsync(x => x.Type == "RotationPlan.Approved"));
        Assert.Equal("Conflict", Kind(await new ReplaceRotationDraftHandler(db, Scope(), new Actor(), new Tenant(TenantId), Clock(), Context())
            .Handle(new ReplaceRotationDraftCommand(plan.Plan.Id, new ReplaceRotationDraftRequest(null, [Entry(seed, 2, "Soybean"), Entry(seed, 3, "Maize")])), default)));

        RotationPlanDetailResponse revision = Value<RotationPlanDetailResponse>(await new CreateRotationRevisionHandler(db, Scope(), new Actor(),
            new Tenant(TenantId), Clock(), Context()).Handle(new CreateRotationRevisionCommand(plan.Plan.Id, new CreateRotationRevisionRequest(null, null)), default));
        Assert.Equal(2, revision.Plan.Revision);
        Assert.Equal(3, revision.Entries.Count);
        Assert.Equal("Ok", Kind(await Approver(db).Handle(new ApproveRotationPlanCommand(revision.Plan.Id), default)));

        RotationPlanSummaryResponse[] listed = Value<RotationPlanSummaryResponse[]>(await new ListRotationPlansHandler(db, Scope())
            .Handle(new ListRotationPlansQuery(seed.FarmId), default));
        Assert.Contains(listed, x => x.Id == plan.Plan.Id && x.Status == RotationPlanStatus.Superseded && x.SupersededByPlanId == revision.Plan.Id);
    }

    [Fact]
    public async Task Rotation_plan_rejects_foreign_fields_single_seasons_and_out_of_scope_farms()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db);
        var handler = new CreateRotationPlanHandler(db, Scope(), new Actor(), new Tenant(TenantId), Clock(), Context());

        Assert.Equal("BadRequest", Kind(await handler.Handle(new CreateRotationPlanCommand(seed.FarmId,
            new CreateRotationPlanRequest(null, "One season", [Entry(seed, 2, "Maize")])), default)));
        Assert.Equal("BadRequest", Kind(await handler.Handle(new CreateRotationPlanCommand(seed.FarmId,
            new CreateRotationPlanRequest(null, "Foreign field", [new(Guid.NewGuid(), seed.SeasonIds[2], "Maize", null),
                Entry(seed, 3, "Maize")])), default)));
        Assert.Equal("NotFound", Kind(await new CreateRotationPlanHandler(db, Scope(Guid.NewGuid()), new Actor(), new Tenant(TenantId), Clock(), Context())
            .Handle(new CreateRotationPlanCommand(seed.FarmId, new CreateRotationPlanRequest(null, "Hidden",
                [Entry(seed, 2, "Maize"), Entry(seed, 3, "Soybean")])), default)));
        Assert.Empty(await db.RotationPlans.ToArrayAsync());
    }

    [Fact]
    public async Task Crop_plan_submission_includes_rotation_check_and_blocking_violations_stop_it()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db);
        await AddRuleAsync(db, RotationRuleKind.MaximumConsecutiveSeasons, RotationRuleSeverity.Warning, RotationSubjectType.Crop, "Cabbage", seasons: 1);

        CropPlan warned = await AddCropPlanAsync(db, seed, seasonIndex: 2, crop: "Cabbage");
        CropPlanSummaryResponse submitted = Value<CropPlanSummaryResponse>(await Submitter(db).Handle(new SubmitCommand(warned.Id), default));
        Assert.Equal(CropPlanStatus.Submitted, submitted.Status);
        Assert.NotNull(submitted.Rotation);
        Assert.Equal(1, submitted.Rotation!.WarningCount);
        Assert.False(submitted.Rotation.HasBlockingViolations);

        await AddRuleAsync(db, RotationRuleKind.ForbiddenSuccession, RotationRuleSeverity.Blocking, RotationSubjectType.Family, "brassica",
            followingType: RotationSubjectType.Crop, following: "Maize");
        CropPlan blocked = await AddCropPlanAsync(db, seed, seasonIndex: 2, crop: "Maize");
        UseCaseResult refused = await Submitter(db).Handle(new SubmitCommand(blocked.Id), default);
        Assert.Equal("Conflict", Kind(refused));
        Assert.Contains("rotation_rules_blocking", Json(refused));
        Assert.Equal(CropPlanStatus.Draft, (await db.CropPlans.SingleAsync(x => x.Id == blocked.Id)).Status);
    }

    [Fact]
    public async Task Crop_plan_submission_without_rules_reports_an_empty_check()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db);
        CropPlan plan = await AddCropPlanAsync(db, seed, seasonIndex: 2, crop: "Maize");

        CropPlanSummaryResponse submitted = Value<CropPlanSummaryResponse>(await Submitter(db).Handle(new SubmitCommand(plan.Id), default));

        Assert.Equal(0, submitted.Rotation!.RulesEvaluated);
        Assert.Empty(submitted.Rotation.Violations);
    }

    [Fact]
    public async Task Existing_rotation_history_route_keeps_its_shape()
    {
        await using PlatformDbContext db = Database();
        Seed seed = await SeedAsync(db);

        CropRotationResponse row = Assert.Single(Value<CropRotationResponse[]>(await new GetRotationHandler(db, Scope())
            .Handle(new GetRotationQuery(seed.FieldId), default)));
        Assert.Equal("Maize", row.Crop);
    }

    private static RotationPlanEntryRequest Entry(Seed seed, int seasonIndex, string? crop) =>
        new(seed.FieldId, seed.SeasonIds[seasonIndex], crop, null);

    private static async Task AddRuleAsync(PlatformDbContext db, RotationRuleKind kind, RotationRuleSeverity severity,
        RotationSubjectType subjectType, string subject, int? seasons = null, RotationSubjectType? followingType = null, string? following = null)
    {
        db.RotationRules.Add(new RotationRule(Guid.NewGuid(), Guid.NewGuid(), 1, $"{kind} {subject}", kind, severity, subjectType,
            subject, followingType, following, seasons, null, Now, "agronomist"));
        await db.SaveChangesAsync();
    }

    private static async Task<CropPlan> AddCropPlanAsync(PlatformDbContext db, Seed seed, int seasonIndex, string crop)
    {
        Guid planId = Guid.NewGuid(), allocationId = Guid.NewGuid(), operationId = Guid.NewGuid();
        var plan = new CropPlan(planId, planId, planId, seed.FarmId, seed.SeasonIds[seasonIndex], $"{crop} plan", "Baseline", "USD", 1, null, Now, "planner");
        db.CropPlans.Add(plan);
        db.CropPlanAllocations.Add(new CropPlanAllocation(allocationId, planId, seed.FieldId, seed.BoundaryId, null, crop, null,
            10m, "ha", 8m, "t", 0.3m, "USD", new DateOnly(2028, 11, 1), new DateOnly(2029, 4, 30)));
        db.PlannedCropOperations.Add(new PlannedCropOperation(operationId, planId, allocationId, "Planting",
            new DateOnly(2028, 11, 1), new DateOnly(2028, 11, 10), 1, null));
        db.CropPlanResourceBudgets.Add(new CropPlanResourceBudget(Guid.NewGuid(), planId, allocationId, operationId,
            PlannedResourceType.Labour, null, "Planting crew", 10m, "h", 5m, "USD"));
        await db.SaveChangesAsync();
        return plan;
    }

    private static async Task<Seed> SeedAsync(PlatformDbContext db)
    {
        Guid farmId = Guid.NewGuid(), fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid();
        var factory = new GeometryFactory(new PrecisionModel(), 4326);
        MultiPolygon boundary = factory.CreateMultiPolygon([factory.CreatePolygon([new(31.01, -17.81), new(31.03, -17.81),
            new(31.03, -17.79), new(31.01, -17.79), new(31.01, -17.81)])]);
        db.Farms.Add(new Farm(farmId, Guid.NewGuid(), "Rotation farm", $"R{farmId:N}"[..10], "ZW", "Africa/Harare"));
        db.FarmFields.Add(new FarmField(fieldId, farmId, "North block"));
        db.FieldBoundaryVersions.Add(new FieldBoundaryVersion(boundaryId, fieldId, boundary, new DateOnly(2025, 1, 1), "test"));
        Guid[] seasons = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        for (int index = 0; index < seasons.Length; index++)
        {
            db.GrowingSeasons.Add(new GrowingSeason(seasons[index], farmId, $"Summer {2026 + index}",
                new DateOnly(2026 + index, 10, 1), new DateOnly(2027 + index, 5, 31),
                index < 2 ? GrowingSeasonStatus.Closed : GrowingSeasonStatus.Planned));
        }

        Guid approvedId = Guid.NewGuid();
        var approved = new CropPlan(approvedId, approvedId, approvedId, farmId, seasons[0], "2026 plan", "Baseline", "USD", 1, null, Now, "planner");
        approved.Submit(Now, "planner");
        approved.Approve(Now, "manager");
        db.CropPlans.Add(approved);
        db.CropPlanAllocations.Add(new CropPlanAllocation(Guid.NewGuid(), approvedId, fieldId, boundaryId, null, "Maize", null,
            10m, "ha", 8m, "t", 0.3m, "USD", new DateOnly(2026, 11, 1), new DateOnly(2027, 4, 30)));
        db.CropZones.Add(new CropZone(Guid.NewGuid(), seasons[1], fieldId, boundaryId, "North cabbage", "Cabbage", null, boundary));

        Guid catalogueId = Guid.NewGuid();
        db.ReferenceCatalogues.Add(new ReferenceCatalogue(catalogueId, "crops", "Crops", "1", "ZW", null, new DateOnly(2026, 1, 1)));
        db.ReferenceCatalogueItems.Add(new ReferenceCatalogueItem(Guid.NewGuid(), catalogueId, "CABBAGE", "Cabbage", null,
            """{"family":"brassica"}""", new DateOnly(2026, 1, 1)));
        db.ReferenceCatalogueItems.Add(new ReferenceCatalogueItem(Guid.NewGuid(), catalogueId, "RAPE", "Rape", null,
            """{"family":"Brassica"}""", new DateOnly(2026, 1, 1)));
        await db.SaveChangesAsync();
        return new Seed(farmId, fieldId, boundaryId, seasons);
    }

    private static ApproveRotationPlanHandler Approver(PlatformDbContext db) =>
        new(db, Scope(), new Actor(), new Tenant(TenantId), Clock(), Context());

    private static SubmitHandler Submitter(PlatformDbContext db) =>
        new(db, Scope(), new Actor(), new Tenant(TenantId), Clock(), Context());

    private static PlatformDbContext Database() => new(
        new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options,
        new Tenant(TenantId));

    private static TimeProvider Clock() => new FixedClock(Now);

    private static UseCaseContext Context() => new(new User(), new Metadata());

    private static FarmScope Scope(Guid? onlyFarm = null) => new(onlyFarm);

    private static T Value<T>(UseCaseResult result) => Assert.IsType<ValueResult<T>>(result).Value!;

    private static string Kind(UseCaseResult result) => result.Accept(new KindVisitor());

    private static string Json(UseCaseResult result) => result.Accept(new JsonVisitor());

    private sealed record Seed(Guid FarmId, Guid FieldId, Guid BoundaryId, Guid[] SeasonIds);

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FarmScope(Guid? onlyFarm) : IOrganisationScopeAccess
    {
        public Task<ResolvedOrganisationScope> ResolveAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ResolvedOrganisationScope(null, null, null, null));
        public Task<bool> CanAccessFarmAsync(Guid farmId, CancellationToken cancellationToken) =>
            Task.FromResult(onlyFarm is null || onlyFarm == farmId);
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
        public string Method => "POST";
        public string Path => "/api/v1/crop-planning";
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

    private sealed class JsonVisitor : IUseCaseResultVisitor<string>
    {
        public string Visit<T>(ValueResult<T> result) => JsonSerializer.Serialize(result.Value);
        public string Visit(ContentResult result) => string.Empty;
    }
}
