using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;


using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.API.Endpoints.PublicEnterprise.IssueTransparencyToken;
/// <summary>Give <c>harvestLotId</c>, or <c>objectType</c> (3 storage lot, 4 delivery, 6 livestock dispatch) with <c>objectId</c>.</summary>
public sealed record IssueTransparencyTokenRequest(Guid? Id, Guid? HarvestLotId, DateTimeOffset? ExpiresAt,
    global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType? ObjectType = null, Guid? ObjectId = null);
