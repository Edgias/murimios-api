using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using EdgIQ.Dispatcher;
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
/// <summary>
/// Issues a retail transparency token. Either <see cref="HarvestLotId"/> (a harvest lot, as before) or
/// <see cref="ObjectType"/> with <see cref="ObjectId"/>: a storage lot (3) or delivery (4) produced from one or
/// more harvest lots, or a livestock dispatch (6) for slaughter, sale or milk collection.
/// </summary>
public sealed record IssueTransparencyTokenRequest(Guid? Id, Guid? HarvestLotId, DateTimeOffset? ExpiresAt,
    TraceObjectType? ObjectType = null, Guid? ObjectId = null);
