using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.AuditEvent;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.SelectProviderAccount;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

/// <summary>
/// Chooses which provider account (John Deere organisation) the connection syncs. The account must be one the user
/// can see and must already be shared with this application on the provider's site; it is stored in the connection
/// configuration under <c>accountId</c> and <c>accountName</c>.
/// </summary>
public sealed class SelectProviderAccountHandler(IPlatformDbContext db, IEnumerable<IProviderAccountDirectory> directories,
    IProviderAccessTokenSource tokens, ITenantContext tenant, IRequestActorContext actor, TimeProvider clock)
    : IRequestHandler<SelectProviderAccountCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(SelectProviderAccountCommand message, CancellationToken cancellationToken)
    {
        IntegrationConnection? connection = await db.IntegrationConnections.SingleOrDefaultAsync(x => x.Id == message.connectionId, cancellationToken);
        if (connection is null) return UseCaseResults.NotFound();
        if (connection.Status == IntegrationConnectionStatus.Disabled)
            return Conflict("integration_connection_disabled", "A disabled connection cannot be changed.");
        string accountId = message.request?.AccountId?.Trim() ?? string.Empty;
        if (accountId.Length is 0 or > 120) return Bad("provider_account_invalid", "An account id of at most 120 characters is required.");
        IProviderAccountDirectory? directory = directories.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase));
        if (directory is null) return Conflict("provider_accounts_not_supported", $"Provider '{connection.ProviderCode}' has no account selection.");
        IReadOnlyList<ProviderAccount> accounts;
        try { accounts = await directory.ListAccountsAsync(await tokens.GetAccessAsync(connection.Id, cancellationToken), cancellationToken); }
        catch (ProviderAdapterException exception) when (exception.Code == IProviderAccessTokenSource.ReconnectRequiredCode)
        { return Conflict(exception.Code, exception.Message); }
        catch (ProviderAdapterException exception)
        {
            return UseCaseResults.Problem(detail: exception.Message, statusCode: 502, title: "Provider unavailable",
                extensions: new Dictionary<string, object?> { ["code"] = exception.Code });
        }
        ProviderAccount? account = accounts.FirstOrDefault(x => x.Id == accountId);
        if (account is null) return Bad("provider_account_unknown", "The signed-in provider user cannot see this account.");
        if (!account.IsConnected)
            return UseCaseResults.Conflict(new { code = "provider_account_not_connected",
                message = "Share this account with MurimiOS on the provider's connections page, then choose it again.", connectUrl = account.ConnectUrl });

        JsonObject root = JsonNode.Parse(string.IsNullOrWhiteSpace(connection.ConfigurationJson) ? "{}" : connection.ConfigurationJson) as JsonObject ?? new JsonObject();
        root[ProviderAccountConfiguration.AccountId] = account.Id;
        root[ProviderAccountConfiguration.AccountName] = account.Name;
        try { connection.Update(connection.Name, root.ToJsonString()); }
        catch (ArgumentException exception) { return Bad("provider_account_invalid", exception.Message); }
        catch (InvalidOperationException exception) { return Conflict("integration_connection_transition", exception.Message); }
        DateTimeOffset now = clock.GetUtcNow();
        string json = JsonSerializer.Serialize(new { connection.Id, connection.ProviderCode, AccountId = account.Id, AccountName = account.Name });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId, "ProviderAccountSelected",
            nameof(IntegrationConnection), connection.Id, null, actor.ScopeOrganisationNodeId, json, Activity.Current?.TraceId.ToString()));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "Integration.ProviderAccountSelected", json, now));
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.Ok(new SelectedProviderAccountResponse(connection.Id, connection.ProviderCode, account.Id, account.Name, connection.Version));
    }

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
