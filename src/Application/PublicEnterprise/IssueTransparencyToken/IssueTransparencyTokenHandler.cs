using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Livestock;
using EdgIQ.MurimiOS.Domain.RetailDisclosurePolicy;
using EdgIQ.MurimiOS.Domain.TransparencyToken;
using EdgIQ.MurimiOS.Domain.HarvestLot;
using EdgIQ.MurimiOS.Domain.TraceEvent;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using Microsoft.EntityFrameworkCore;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
namespace EdgIQ.MurimiOS.Application.PublicEnterprise.IssueTransparencyToken;
using TraceEvent = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEvent;

using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using DisclosurePolicyStatus = global::EdgIQ.MurimiOS.Domain.RetailDisclosurePolicy.DisclosurePolicyStatus;
using RetailDisclosurePolicy = global::EdgIQ.MurimiOS.Domain.RetailDisclosurePolicy.RetailDisclosurePolicy;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;
using TransparencyToken = global::EdgIQ.MurimiOS.Domain.TransparencyToken.TransparencyToken;
using LivestockDispatchPurpose = global::EdgIQ.MurimiOS.Domain.LivestockDispatch.LivestockDispatchPurpose;

public sealed class IssueTransparencyTokenHandler(IPlatformDbContext db, IRequestActorContext actor, ITenantContext tenant) : IRequestHandler<IssueTransparencyTokenCommand, UseCaseResult>
{
    public Task<UseCaseResult> Handle(IssueTransparencyTokenCommand message, CancellationToken cancellationToken) => IssueTransparencyTokenAsync(message.policyId, message.request, db, actor, tenant, cancellationToken);

    private static async Task<UseCaseResult> IssueTransparencyTokenAsync(Guid policyId, IssueTransparencyTokenRequest request,
        IPlatformDbContext db, IRequestActorContext actor, ITenantContext tenant, CancellationToken ct)
    {
        RetailDisclosurePolicy? policy = await db.RetailDisclosurePolicies.SingleOrDefaultAsync(x => x.Id == policyId && x.Status == DisclosurePolicyStatus.Published, ct); if (policy is null) return UseCaseResults.NotFound();
        TraceObjectType objectType = request.ObjectType ?? TraceObjectType.HarvestLot;
        Guid? requestedId = objectType == TraceObjectType.HarvestLot ? request.ObjectId ?? request.HarvestLotId : request.ObjectId;
        if (requestedId is not { } objectId || objectId == Guid.Empty || request.HarvestLotId.HasValue && request.ObjectId.HasValue && request.HarvestLotId != request.ObjectId
            || objectType != TraceObjectType.HarvestLot && request.HarvestLotId.HasValue)
            return Bad("transparency_object_invalid", "Give either harvestLotId, or objectType with objectId.");
        UseCaseResult? rejected = objectType switch
        {
            TraceObjectType.HarvestLot => await ValidateHarvestLotAsync(policy, objectId, db, ct),
            TraceObjectType.StorageLot or TraceObjectType.Delivery => await ValidateProductAsync(policy, objectType, objectId, db, ct),
            TraceObjectType.LivestockDispatch => await ValidateLivestockProductAsync(policy, objectId, db, ct),
            _ => Bad("transparency_object_invalid", "Only harvest lots, storage lots, deliveries and livestock dispatches can be disclosed.")
        };
        if (rejected is not null) return rejected;
        DateTimeOffset now = DateTimeOffset.UtcNow; (string raw, string prefix, string hash) = Secret("mro_trace");
        try { var token = new TransparencyToken(Id(request.Id), policyId, objectType, objectId, prefix, hash, now, request.ExpiresAt, actor.Subject); db.TransparencyTokens.Add(token); db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "RetailTransparency.TokenIssued", JsonSerializer.Serialize(new { token.Id, token.PolicyId, token.ObjectId, token.ExpiresAt }), now)); await db.SaveChangesAsync(ct); return UseCaseResults.Created($"/api/v1/retail-transparency/tokens/{token.Id}", new { token, publicToken = raw, resolverPath = $"/api/public/v1/transparency/{raw}" }); }
        catch (ArgumentException e) { return Bad("transparency_token_invalid", e.Message); }
    }

    private static async Task<UseCaseResult?> ValidateHarvestLotAsync(RetailDisclosurePolicy policy, Guid harvestLotId, IPlatformDbContext db, CancellationToken ct)
    {
        if (policy.DataGrantId is null)
        {
            Guid? farmId = await (from lot in db.HarvestLots where lot.Id == harvestLotId join zone in db.CropZones on lot.CropZoneId equals zone.Id join season in db.GrowingSeasons on zone.SeasonId equals season.Id select (Guid?)season.FarmId).SingleOrDefaultAsync(ct);
            if (farmId is null || policy.FarmIds.Length > 0 && !policy.FarmIds.Contains(farmId.Value)) return Bad("harvest_scope_invalid", "Harvest lot is outside the disclosure policy.");
        }
        else
        {
            bool granted = await db.Set<GrantedHarvestLotProjection>().FromSql($"SELECT * FROM supply.read_granted_harvest_lots({policy.DataGrantId.Value})").AnyAsync(x => x.HarvestLotId == harvestLotId, ct);
            if (!granted) return Bad("grant_harvest_invalid", "The grant does not disclose this harvest lot.");
        }
        return null;
    }

    // A storage lot or delivery is disclosed with every harvest lot it was made from. Under a data grant the
    // product must be in the producer's granted farm scope and the grant must include traceability, because
    // the resolver walks the producer's trace links.
    private static async Task<UseCaseResult?> ValidateProductAsync(RetailDisclosurePolicy policy, TraceObjectType objectType, Guid objectId, IPlatformDbContext db, CancellationToken ct)
    {
        if (policy.DataGrantId is null)
        {
            Guid? farmId = objectType == TraceObjectType.StorageLot
                ? await db.StorageLots.Where(x => x.Id == objectId).Select(x => (Guid?)x.FarmId).SingleOrDefaultAsync(ct)
                : await db.Deliveries.Where(x => x.Id == objectId).Select(x => (Guid?)x.FarmId).SingleOrDefaultAsync(ct);
            if (farmId is null || policy.FarmIds.Length > 0 && !policy.FarmIds.Contains(farmId.Value)) return Bad("product_scope_invalid", "Product is outside the disclosure policy.");
            return null;
        }
        Guid grantId = policy.DataGrantId.Value; int type = (int)objectType;
        bool granted = await db.Database.SqlQuery<bool>($"SELECT retail.granted_product_producer({grantId}, {type}, {objectId}) IS NOT NULL AS \"Value\"").SingleAsync(ct);
        return granted ? null : Bad("grant_product_invalid", "The grant does not disclose this product and its lineage.");
    }

    // Only slaughter, sale and milk-collection dispatches are products. A dispatch made under a withdrawal
    // override, or one that a later-recorded treatment places inside a withdrawal period, cannot be disclosed.
    private static async Task<UseCaseResult?> ValidateLivestockProductAsync(RetailDisclosurePolicy policy, Guid dispatchId, IPlatformDbContext db, CancellationToken ct)
    {
        if (policy.DataGrantId is not null) return Bad("grant_livestock_unsupported", "Data grants do not cover livestock; use a policy for your own farms.");
        var dispatch = await (from item in db.LivestockDispatches where item.Id == dispatchId join subject in db.LivestockSubjects on item.SubjectId equals subject.Id select new { item.SubjectId, item.Purpose, item.DispatchedAt, item.OverrideReason, subject.FarmId }).SingleOrDefaultAsync(ct);
        if (dispatch is null || policy.FarmIds.Length > 0 && !policy.FarmIds.Contains(dispatch.FarmId)) return Bad("product_scope_invalid", "Product is outside the disclosure policy.");
        if (dispatch.Purpose == LivestockDispatchPurpose.Movement) return Bad("livestock_product_invalid", "Only slaughter, sale and milk-collection dispatches are livestock products.");
        LivestockWithdrawalHold[] holds = await LivestockWithdrawalHolds.ActiveAsync(db, dispatch.SubjectId, dispatch.Purpose, dispatch.DispatchedAt, ct);
        if (dispatch.OverrideReason is not null || holds.Length > 0)
            return UseCaseResults.Conflict(new { code = "withdrawal_hold_active", message = "The animal or group was inside a medicine withdrawal period when dispatched.", blockedUntil = holds.Select(x => x.HoldUntil).Cast<DateTimeOffset?>().Max() });
        return null;
    }

    private static void Add(Dictionary<string, object?> target, string[] attributes, string key, object? value) { if (attributes.Contains(key, StringComparer.Ordinal)) target[key] = value; }

    private static (string Secret, string Prefix, string Hash) Secret(string prefix) { string raw = $"{prefix}_{EdgIQ.MurimiOS.Application.Common.TextEncoding.Base64UrlEncoding.Encode(RandomNumberGenerator.GetBytes(32))}"; return (raw, raw[..Math.Min(16, raw.Length)], Sha(raw)); }

    private static string Sha(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static Guid Id(Guid? value) => value is { } id && id != Guid.Empty ? id : Guid.NewGuid();

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message }); 
}
