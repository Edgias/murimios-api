using System.Diagnostics;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using IntegrationCategory = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCategory;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

public sealed record LedgerConnection(IntegrationConnection Connection, IAccountingLedgerClient Client);

/// <summary>Shared plumbing for the accounting-ledger use cases: connection lookup, failure mapping and audit records.</summary>
public static class AccountingLedgerAccess
{
    /// <summary>Finds an accounting connection whose provider has a registered ledger client.</summary>
    public static async Task<(LedgerConnection? Ledger, UseCaseResult? Error)> FindAsync(IPlatformDbContext db,
        IEnumerable<IAccountingLedgerClient> clients, Guid connectionId, bool requireActive, CancellationToken cancellationToken)
    {
        IntegrationConnection? connection = await db.IntegrationConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == connectionId && x.Category == IntegrationCategory.Accounting, cancellationToken);
        if (connection is null) return (null, UseCaseResults.NotFound());
        IAccountingLedgerClient? client = clients.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase));
        if (client is null)
            return (null, Error("accounting_provider_unsupported", $"No ledger client is registered for provider '{connection.ProviderCode}'.", 422));
        if (requireActive && connection.Status != IntegrationConnectionStatus.Active)
            return (null, Error(connection.Status == IntegrationConnectionStatus.NeedsReconnect ? "accounting_reconnect_required" : "accounting_connection_inactive",
                connection.Status == IntegrationConnectionStatus.NeedsReconnect
                    ? "The accounting connection lost its authorisation; reconnect it before posting."
                    : "The accounting connection must be active.", 409));
        return (new LedgerConnection(connection, client), null);
    }

    /// <summary>Maps a provider failure to a response; tokens never reach the message.</summary>
    public static UseCaseResult Failure(ProviderAdapterException exception) => exception.Code switch
    {
        "oauth_reconnect_required" => Error("accounting_reconnect_required",
            "The accounting connection lost its authorisation; reconnect it in the integrations settings.", 409),
        _ when exception.Retriable => UseCaseResults.Json(new { code = exception.Code, message = exception.Message, retryable = true }, statusCode: 503),
        _ => UseCaseResults.Json(new { code = exception.Code, message = exception.Message, retryable = false }, statusCode: 502)
    };

    public static UseCaseResult Error(string code, string message, int status) => status switch
    {
        400 => UseCaseResults.BadRequest(new { code, message }),
        409 => UseCaseResults.Conflict(new { code, message }),
        422 => UseCaseResults.UnprocessableEntity(new { code, message }),
        _ => UseCaseResults.Json(new { code, message }, statusCode: status)
    };

    public static void AddEvent(IPlatformDbContext db, ITenantContext tenant, IRequestActorContext actor, string entityType,
        Guid entityId, Guid? farmId, string action, string eventType, object payload, DateTimeOffset now, UseCaseContext context)
    {
        string json = JsonSerializer.Serialize(payload);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
            action, entityType, entityId, farmId, actor.ScopeOrganisationNodeId, json,
            Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, eventType, json, now));
    }

    /// <summary>Serialises work on one row across API instances (PostgreSQL only; other providers rely on optimistic concurrency).</summary>
    public static async Task LockAsync(IPlatformDbContext db, string key, CancellationToken cancellationToken)
    {
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true)
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", cancellationToken);
    }
}
