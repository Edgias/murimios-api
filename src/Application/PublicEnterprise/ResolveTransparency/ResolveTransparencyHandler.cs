using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Livestock;
using EdgIQ.MurimiOS.Domain.ComplianceAssessment;
using EdgIQ.MurimiOS.Domain.TransparencyToken;
using EdgIQ.MurimiOS.Domain.HarvestLot;
using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Domain.TraceEvent;
using Microsoft.EntityFrameworkCore;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
namespace EdgIQ.MurimiOS.Application.PublicEnterprise.ResolveTransparency;
using ComplianceAssessment = global::EdgIQ.MurimiOS.Domain.ComplianceAssessment.ComplianceAssessment;
using TraceEvent = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEvent;
using TransparencyToken = global::EdgIQ.MurimiOS.Domain.TransparencyToken.TransparencyToken;

using ComplianceAssessmentStatus = global::EdgIQ.MurimiOS.Domain.ComplianceAssessment.ComplianceAssessmentStatus;
using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using TraceLink = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceLink;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;
using TransparencyAccessLog = global::EdgIQ.MurimiOS.Domain.TransparencyToken.TransparencyAccessLog;
using TraceObjectRole = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectRole;
using TraceRelationshipType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceRelationshipType;
using LivestockDispatchPurpose = global::EdgIQ.MurimiOS.Domain.LivestockDispatch.LivestockDispatchPurpose;
using LivestockSubjectKind = global::EdgIQ.MurimiOS.Domain.LivestockSubject.LivestockSubjectKind;

public sealed class ResolveTransparencyHandler(UseCaseContext context, IPlatformDbContext db, IMutableTenantContext tenant) : IRequestHandler<ResolveTransparencyQuery, UseCaseResult>
{
    public Task<UseCaseResult> Handle(ResolveTransparencyQuery message, CancellationToken cancellationToken) => ResolveTransparencyAsync(message.token, context, db, tenant, cancellationToken);

    private static async Task<UseCaseResult> ResolveTransparencyAsync(string token, UseCaseContext context, IPlatformDbContext db, IMutableTenantContext tenant, CancellationToken ct)
    {
        string hash = Sha(token); TransparencyIdentity? identity = await ResolveTransparencyIdentityAsync(hash, db, ct); if (identity is null) return UseCaseResults.NotFound(); tenant.Resolve(identity.TenantId);
        Dictionary<string, object?> response = new() { ["brand"] = identity.PublicBrandName, ["locale"] = identity.Locale, ["verifiedAt"] = DateTimeOffset.UtcNow };
        TraceObjectType objectType = await db.TransparencyTokens.AsNoTracking().Where(x => x.Id == identity.TokenId).Select(x => x.ObjectType).SingleAsync(ct);
        if (objectType != TraceObjectType.HarvestLot)
        {
            bool resolved = objectType switch
            {
                TraceObjectType.StorageLot or TraceObjectType.Delivery => await ResolveProductAsync(objectType, hash, identity, response, db, ct),
                TraceObjectType.LivestockDispatch => await ResolveLivestockProductAsync(identity, response, db, ct),
                _ => false
            };
            if (!resolved) return UseCaseResults.NotFound();
        }
        else if (identity.DataGrantId is null)
        {
            var row = await (from lot in db.HarvestLots.AsNoTracking() where lot.Id == identity.ObjectId join zone in db.CropZones.AsNoTracking() on lot.CropZoneId equals zone.Id join season in db.GrowingSeasons.AsNoTracking() on zone.SeasonId equals season.Id join farm in db.Farms.AsNoTracking() on season.FarmId equals farm.Id select new { lot, zone, season, farm }).SingleOrDefaultAsync(ct);
            if (row is null || identity.FarmIds.Length > 0 && !identity.FarmIds.Contains(row.farm.Id)) return UseCaseResults.NotFound();
            Add(response, identity.Attributes, "origin", new { farm = row.farm.Name, row.farm.CountryCode }); Add(response, identity.Attributes, "crop", row.zone.Crop); Add(response, identity.Attributes, "variety", row.zone.Variety); Add(response, identity.Attributes, "lotCode", row.lot.LotCode); Add(response, identity.Attributes, "harvestedAt", row.lot.HarvestedAt); Add(response, identity.Attributes, "quantity", new { row.lot.Quantity, row.lot.Unit });
            if (identity.Attributes.Contains("quality")) response["quality"] = await db.QualityAssessments.AsNoTracking().Where(x => x.ObjectType == TraceObjectType.HarvestLot && x.ObjectId == identity.ObjectId).OrderByDescending(x => x.AssessedAt).Select(x => new { x.Metric, x.NumericResult, x.TextResult, x.Unit, x.Passed, x.AssessedAt }).ToArrayAsync(ct);
            if (identity.Attributes.Contains("compliance")) response["compliance"] = await db.ComplianceAssessments.AsNoTracking().Where(x => x.FarmId == row.farm.Id && x.Status == ComplianceAssessmentStatus.Completed).OrderByDescending(x => x.CompletedAt).Select(x => new { x.ScorePercent, x.Conforms, x.CompletedAt }).FirstOrDefaultAsync(ct);
            if (identity.Attributes.Contains("lineage")) response["lineage"] = TraceGraph(identity.ObjectId, await db.TraceLinks.AsNoTracking().ToArrayAsync(ct));
        }
        else
        {
            JsonElement? presentation = await ReadGrantedPresentationAsync(hash, db, ct); if (presentation is null) return UseCaseResults.NotFound();
            foreach (JsonProperty property in presentation.Value.EnumerateObject()) response[property.Name] = property.Value.Clone();
            if (identity.Attributes.Contains("lineage")) response["lineage"] = await db.Set<GrantedTraceLinkProjection>().FromSql($"SELECT * FROM supply.read_granted_trace_links({identity.DataGrantId.Value}, {identity.ObjectId})").AsNoTracking().ToArrayAsync(ct);
        }
        db.TransparencyAccessLogs.Add(new TransparencyAccessLog(Guid.NewGuid(), identity.TokenId, DateTimeOffset.UtcNow, "Allowed", context.User.CorrelationId, RemoteHash(context), HeaderHash(context.User.Header("User-Agent")))); await db.SaveChangesAsync(ct); return UseCaseResults.Ok(response);
    }


    // Storage lot or delivery: walk lineage backwards to every contributing harvest lot. Each origin carries its
    // share of the product's mass. An origin the policy (own farms) or the data grant (producer farms, seasons,
    // commodities) does not cover is listed as an undisclosed contributor: share only, no identity.
    private static async Task<bool> ResolveProductAsync(TraceObjectType objectType, string hash, TransparencyIdentity identity,
        Dictionary<string, object?> response, IPlatformDbContext db, CancellationToken ct)
    {
        string[] attributes = identity.Attributes;
        IReadOnlyList<ProductLineageEdge> edges; bool complete;
        var product = new Dictionary<string, object?> { ["objectType"] = objectType };
        if (identity.DataGrantId is null)
        {
            var root = objectType == TraceObjectType.StorageLot
                ? await db.StorageLots.AsNoTracking().Where(x => x.Id == identity.ObjectId).Select(x => new { x.FarmId, LotCode = x.LotCode, Crop = (string?)x.Crop, x.Variety, PackedAt = (DateTimeOffset?)x.PackedAt }).SingleOrDefaultAsync(ct)
                : await db.Deliveries.AsNoTracking().Where(x => x.Id == identity.ObjectId).Select(x => new { x.FarmId, LotCode = x.DeliveryNumber, Crop = (string?)null, Variety = (string?)null, PackedAt = (DateTimeOffset?)null }).SingleOrDefaultAsync(ct);
            if (root is null || identity.FarmIds.Length > 0 && !identity.FarmIds.Contains(root.FarmId)) return false;
            Add(product, attributes, "lotCode", root.LotCode); Add(product, attributes, "crop", root.Crop); Add(product, attributes, "variety", root.Variety);
            (edges, complete) = await WalkOwnLineageAsync(objectType, identity.ObjectId, db, ct);
        }
        else
        {
            Guid grantId = identity.DataGrantId.Value; int type = (int)objectType; Guid rootId = identity.ObjectId;
            GrantedLineageRow[] rows = await db.Database.SqlQuery<GrantedLineageRow>($"SELECT * FROM retail.read_granted_product_lineage({grantId}, {type}, {rootId})").ToArrayAsync(ct);
            if (rows.Length == 0 && await db.Database.SqlQuery<bool>($"SELECT retail.granted_product_producer({grantId}, {type}, {rootId}) IS NULL AS \"Value\"").SingleAsync(ct)) return false;
            edges = rows.Select(x => new ProductLineageEdge(x.EventId, (TraceObjectType)x.FromType, x.FromId, (TraceObjectType)x.ToType, x.ToId, (TraceRelationshipType)x.Relationship, x.FromQuantity, x.ToQuantity, x.Unit)).ToArray();
            complete = rows.Length < GrantedLineageRowLimit && NodeCount(objectType, identity.ObjectId, edges) <= ProductLineage.MaximumNodes;
        }

        ProductLineageResult lineage = ProductLineage.Compute(objectType, identity.ObjectId, edges);
        if (lineage.ProductQuantity is { } productQuantity) Add(product, attributes, "quantity", new { Quantity = Round(productQuantity), lineage.Unit });
        var origins = new List<Dictionary<string, object?>>(); var undisclosed = new HashSet<Guid>();
        Dictionary<Guid, OwnOrigin> own = identity.DataGrantId is null ? await LoadOwnOriginsAsync(lineage.HarvestOrigins.Select(x => x.ObjectId).ToArray(), db, ct) : [];
        foreach (ProductLineageNode node in lineage.HarvestOrigins)
        {
            decimal share = lineage.Shares[node];
            var origin = new Dictionary<string, object?> { ["share"] = Math.Round(share, 6) };
            if (lineage.ProductQuantity is { } total && attributes.Contains("quantity", StringComparer.Ordinal)) origin["contribution"] = new { Quantity = Round(total * share), lineage.Unit };
            bool disclosed;
            if (identity.DataGrantId is null)
            {
                disclosed = own.TryGetValue(node.ObjectId, out OwnOrigin? row) && (identity.FarmIds.Length == 0 || identity.FarmIds.Contains(row.FarmId));
                if (disclosed) await AddOwnOriginAsync(origin, row!, attributes, db, ct);
            }
            else
            {
                Guid originId = node.ObjectId;
                string? json = await db.Database.SqlQuery<string?>($"SELECT retail.resolve_granted_origin_presentation({hash}, {originId})::text AS \"Value\"").SingleAsync(ct);
                disclosed = !string.IsNullOrWhiteSpace(json);
                if (disclosed) foreach (JsonProperty property in JsonSerializer.Deserialize<JsonElement>(json!).EnumerateObject()) origin[property.Name] = property.Value.Clone();
            }
            origin["disclosed"] = disclosed;
            if (!disclosed) undisclosed.Add(node.ObjectId);
            origins.Add(origin);
        }
        response["product"] = product; response["origins"] = origins; response["lineageComplete"] = complete;
        if (attributes.Contains("lineage", StringComparer.Ordinal))
        {
            ProductLineageEdge[] shown = edges.Where(x => !(x.FromType == TraceObjectType.HarvestLot && undisclosed.Contains(x.FromId))).ToArray();
            var nodes = new HashSet<(TraceObjectType, Guid)> { (objectType, identity.ObjectId) };
            foreach (ProductLineageEdge edge in shown) { nodes.Add((edge.FromType, edge.FromId)); nodes.Add((edge.ToType, edge.ToId)); }
            response["lineage"] = new { root = new { objectType, objectId = identity.ObjectId }, nodes = nodes.Select(x => new { objectType = x.Item1, objectId = x.Item2 }), links = shown.Select(x => new { fromType = x.FromType, fromId = x.FromId, toType = x.ToType, toId = x.ToId, relationship = x.Relationship }).Distinct() };
        }
        return true;
    }

    private static async Task<(IReadOnlyList<ProductLineageEdge> Edges, bool Complete)> WalkOwnLineageAsync(TraceObjectType rootType, Guid rootId, IPlatformDbContext db, CancellationToken ct)
    {
        var visited = new HashSet<(TraceObjectType, Guid)> { (rootType, rootId) }; var frontier = new List<(TraceObjectType Type, Guid Id)> { (rootType, rootId) };
        var links = new List<TraceLink>(); bool complete = true;
        for (int depth = 0; depth < ProductLineage.MaximumDepth && frontier.Count > 0; depth++)
        {
            Guid[] ids = frontier.Select(x => x.Id).Distinct().ToArray(); var wanted = frontier.ToHashSet();
            TraceLink[] found = (await db.TraceLinks.AsNoTracking().Where(x => ids.Contains(x.ToId)).ToArrayAsync(ct)).Where(x => wanted.Contains((x.ToType, x.ToId))).ToArray();
            frontier = [];
            foreach (TraceLink link in found)
            {
                if (!visited.Contains((link.FromType, link.FromId)))
                {
                    if (visited.Count >= ProductLineage.MaximumNodes) { complete = false; continue; }
                    visited.Add((link.FromType, link.FromId)); frontier.Add((link.FromType, link.FromId));
                }
                links.Add(link);
            }
            if (depth == ProductLineage.MaximumDepth - 1 && frontier.Count > 0) complete = false;
        }
        Guid[] eventIds = links.Select(x => x.EventId).Distinct().ToArray();
        var quantities = (await db.TraceEventObjects.AsNoTracking().Where(x => eventIds.Contains(x.EventId) && x.Quantity != null).Select(x => new { x.EventId, x.ObjectType, x.ObjectId, x.Role, x.Quantity, x.Unit }).ToArrayAsync(ct))
            .GroupBy(x => (x.EventId, x.ObjectType, x.ObjectId, x.Role)).ToDictionary(x => x.Key, x => (Quantity: x.Sum(y => y.Quantity ?? 0), Unit: x.First().Unit));
        ProductLineageEdge[] edges = links.Select(x =>
        {
            bool hasInput = quantities.TryGetValue((x.EventId, x.FromType, x.FromId, TraceObjectRole.Input), out var input);
            bool hasOutput = quantities.TryGetValue((x.EventId, x.ToType, x.ToId, TraceObjectRole.Output), out var output);
            return new ProductLineageEdge(x.EventId, x.FromType, x.FromId, x.ToType, x.ToId, x.Relationship, hasInput ? input.Quantity : null, hasOutput ? output.Quantity : null, hasInput ? input.Unit : hasOutput ? output.Unit : null);
        }).ToArray();
        return (edges, complete);
    }

    private static async Task<Dictionary<Guid, OwnOrigin>> LoadOwnOriginsAsync(Guid[] harvestLotIds, IPlatformDbContext db, CancellationToken ct) =>
        await (from lot in db.HarvestLots.AsNoTracking() where harvestLotIds.Contains(lot.Id) join zone in db.CropZones.AsNoTracking() on lot.CropZoneId equals zone.Id join season in db.GrowingSeasons.AsNoTracking() on zone.SeasonId equals season.Id join farm in db.Farms.AsNoTracking() on season.FarmId equals farm.Id
            select new OwnOrigin(lot.Id, farm.Id, farm.Name, farm.CountryCode, zone.Crop, zone.Variety, lot.LotCode, lot.HarvestedAt, lot.Quantity, lot.Unit)).ToDictionaryAsync(x => x.HarvestLotId, ct);

    private static async Task AddOwnOriginAsync(Dictionary<string, object?> origin, OwnOrigin row, string[] attributes, IPlatformDbContext db, CancellationToken ct)
    {
        Add(origin, attributes, "origin", new { farm = row.FarmName, row.CountryCode }); Add(origin, attributes, "crop", row.Crop); Add(origin, attributes, "variety", row.Variety); Add(origin, attributes, "lotCode", row.LotCode); Add(origin, attributes, "harvestedAt", row.HarvestedAt); Add(origin, attributes, "quantity", new { row.Quantity, row.Unit });
        if (attributes.Contains("quality")) origin["quality"] = await db.QualityAssessments.AsNoTracking().Where(x => x.ObjectType == TraceObjectType.HarvestLot && x.ObjectId == row.HarvestLotId).OrderByDescending(x => x.AssessedAt).Select(x => new { x.Metric, x.NumericResult, x.TextResult, x.Unit, x.Passed, x.AssessedAt }).ToArrayAsync(ct);
        if (attributes.Contains("compliance")) origin["compliance"] = await LatestComplianceAsync(row.FarmId, db, ct);
    }

    // Livestock product: a slaughter, sale or milk-collection dispatch of an animal or group. Its origin is the
    // dispatched subject; withdrawal status is re-evaluated at the dispatch date on every resolve.
    private static async Task<bool> ResolveLivestockProductAsync(TransparencyIdentity identity, Dictionary<string, object?> response, IPlatformDbContext db, CancellationToken ct)
    {
        if (identity.DataGrantId is not null) return false;
        string[] attributes = identity.Attributes;
        var row = await (from dispatch in db.LivestockDispatches.AsNoTracking() where dispatch.Id == identity.ObjectId join subject in db.LivestockSubjects.AsNoTracking() on dispatch.SubjectId equals subject.Id join farm in db.Farms.AsNoTracking() on subject.FarmId equals farm.Id select new { dispatch, subject, farm }).SingleOrDefaultAsync(ct);
        if (row is null || row.dispatch.Purpose == LivestockDispatchPurpose.Movement) return false;
        bool disclosed = identity.FarmIds.Length == 0 || identity.FarmIds.Contains(row.farm.Id);
        var product = new Dictionary<string, object?> { ["objectType"] = TraceObjectType.LivestockDispatch, ["purpose"] = row.dispatch.Purpose };
        Add(product, attributes, "dispatchedAt", row.dispatch.DispatchedAt);
        bool clear = row.dispatch.OverrideReason is null && (await LivestockWithdrawalHolds.ActiveAsync(db, row.subject.Id, row.dispatch.Purpose, row.dispatch.DispatchedAt, ct)).Length == 0;
        product["withdrawalClear"] = clear;
        var origin = new Dictionary<string, object?> { ["share"] = 1m, ["disclosed"] = disclosed, ["subjectKind"] = row.subject.Kind };
        if (disclosed)
        {
            Add(origin, attributes, "origin", new { farm = row.farm.Name, row.farm.CountryCode }); Add(origin, attributes, "species", row.subject.Species);
            if (attributes.Contains("compliance")) origin["compliance"] = await LatestComplianceAsync(row.farm.Id, db, ct);
        }
        response["product"] = product; response["origins"] = new[] { origin }; response["lineageComplete"] = true;
        if (disclosed && attributes.Contains("lineage", StringComparer.Ordinal))
        {
            DateTimeOffset at = row.dispatch.DispatchedAt;
            int? members = row.subject.Kind == LivestockSubjectKind.Group ? await db.LivestockGroupMemberships.AsNoTracking().CountAsync(x => x.GroupId == row.subject.Id && x.JoinedAt <= at && (x.LeftAt == null || x.LeftAt > at), ct) : null;
            response["lineage"] = new { subjectKind = row.subject.Kind, memberCount = members };
        }
        return true;
    }

    private static async Task<object?> LatestComplianceAsync(Guid farmId, IPlatformDbContext db, CancellationToken ct) =>
        await db.ComplianceAssessments.AsNoTracking().Where(x => x.FarmId == farmId && x.Status == ComplianceAssessmentStatus.Completed).OrderByDescending(x => x.CompletedAt).Select(x => new { x.ScorePercent, x.Conforms, x.CompletedAt }).FirstOrDefaultAsync(ct);

    private static int NodeCount(TraceObjectType rootType, Guid rootId, IEnumerable<ProductLineageEdge> edges) => edges.Select(x => (x.FromType, x.FromId)).Append((rootType, rootId)).Distinct().Count();

    private static decimal Round(decimal value) => Math.Round(value, 3);

    private const int GrantedLineageRowLimit = 2000;

    private sealed record OwnOrigin(Guid HarvestLotId, Guid FarmId, string FarmName, string CountryCode, string Crop, string? Variety, string LotCode, DateTimeOffset HarvestedAt, decimal Quantity, string Unit);

    private sealed class GrantedLineageRow { public Guid EventId { get; set; } public int FromType { get; set; } public Guid FromId { get; set; } public int ToType { get; set; } public Guid ToId { get; set; } public int Relationship { get; set; } public decimal? FromQuantity { get; set; } public decimal? ToQuantity { get; set; } public string? Unit { get; set; } public int Depth { get; set; } }

    private static async Task<TransparencyIdentity?> ResolveTransparencyIdentityAsync(string hash, IPlatformDbContext db, CancellationToken ct)
    {
        TransparencyIdentity? result = null; await db.Database.OpenConnectionAsync(ct); try { await using var command = db.Database.GetDbConnection().CreateCommand(); command.CommandText = "select tenant_id,token_id,policy_id,object_id,data_grant_id,public_brand_name,locale,attributes,farm_ids from retail.resolve_transparency_token(@hash)"; var parameter = command.CreateParameter(); parameter.ParameterName = "hash"; parameter.Value = hash; command.Parameters.Add(parameter); await using var reader = await command.ExecuteReaderAsync(ct); if (await reader.ReadAsync(ct)) result = new(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), reader.IsDBNull(4) ? null : reader.GetGuid(4), reader.GetString(5), reader.GetString(6), reader.GetFieldValue<string[]>(7), reader.GetFieldValue<Guid[]>(8)); } finally { await db.Database.CloseConnectionAsync(); } return result;
    }


    private static async Task<JsonElement?> ReadGrantedPresentationAsync(string hash, IPlatformDbContext db, CancellationToken ct)
    {
        string? json; await db.Database.OpenConnectionAsync(ct); try { await using var command = db.Database.GetDbConnection().CreateCommand(); command.CommandText = "select retail.resolve_granted_transparency_presentation(@hash)::text"; var parameter = command.CreateParameter(); parameter.ParameterName = "hash"; parameter.Value = hash; command.Parameters.Add(parameter); json = await command.ExecuteScalarAsync(ct) as string; } finally { await db.Database.CloseConnectionAsync(); }
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<JsonElement>(json);
    }

    private static object TraceGraph(Guid root, IReadOnlyList<TraceLink> links) { var nodes = new HashSet<(TraceObjectType, Guid)> { (TraceObjectType.HarvestLot, root) }; var selected = new List<TraceLink>(); for (int depth = 0; depth < 25; depth++) { TraceLink[] next = links.Where(x => nodes.Contains((x.FromType, x.FromId)) && !nodes.Contains((x.ToType, x.ToId))).ToArray(); if (next.Length == 0) break; selected.AddRange(next); foreach (TraceLink x in next) nodes.Add((x.ToType, x.ToId)); } return new { root = new { objectType = TraceObjectType.HarvestLot, objectId = root }, nodes = nodes.Select(x => new { objectType = x.Item1, objectId = x.Item2 }), links = selected }; }

    private static void Add(Dictionary<string, object?> target, string[] attributes, string key, object? value) { if (attributes.Contains(key, StringComparer.Ordinal)) target[key] = value; }

    private static string Sha(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string? RemoteHash(UseCaseContext context) => context.User.RemoteAddress is { } address ? Sha(address.ToString()) : null;

    private static string? HeaderHash(string? value) => string.IsNullOrWhiteSpace(value) ? null : Sha(value);

    private static Guid Id(Guid? value) => value is { } id && id != Guid.Empty ? id : Guid.NewGuid();

    private sealed record TransparencyIdentity(Guid TenantId, Guid TokenId, Guid PolicyId, Guid ObjectId, Guid? DataGrantId, string PublicBrandName, string Locale, string[] Attributes, Guid[] FarmIds);

}
