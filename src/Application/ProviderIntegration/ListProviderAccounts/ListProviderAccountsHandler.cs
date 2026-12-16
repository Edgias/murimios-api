using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.ListProviderAccounts;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;

/// <summary>
/// Lists the provider accounts (John Deere organisations) the authorised user can sync, marking which ones still need
/// to be shared with this application on the provider's site and which one the connection uses.
/// </summary>
public sealed class ListProviderAccountsHandler(IPlatformDbContext db, IEnumerable<IProviderAccountDirectory> directories,
    IProviderAccessTokenSource tokens) : IRequestHandler<ListProviderAccountsQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListProviderAccountsQuery message, CancellationToken cancellationToken)
    {
        IntegrationConnection? connection = await db.IntegrationConnections.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.connectionId, cancellationToken);
        if (connection is null) return UseCaseResults.NotFound();
        IProviderAccountDirectory? directory = directories.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase));
        if (directory is null) return Conflict("provider_accounts_not_supported", $"Provider '{connection.ProviderCode}' has no account selection.");
        try
        {
            OAuthAccess access = await tokens.GetAccessAsync(connection.Id, cancellationToken);
            IReadOnlyList<ProviderAccount> accounts = await directory.ListAccountsAsync(access, cancellationToken);
            string? selected = Selected(connection.ConfigurationJson);
            return UseCaseResults.Ok(new ProviderAccountListResponse(connection.Id, connection.ProviderCode, selected,
                accounts.Select(x => new ProviderAccountResponse(x.Id, x.Name, x.Type, x.IsConnected, x.ConnectUrl, x.Id == selected)).ToArray()));
        }
        catch (ProviderAdapterException exception) when (exception.Code == IProviderAccessTokenSource.ReconnectRequiredCode)
        {
            return Conflict(exception.Code, exception.Message);
        }
        catch (ProviderAdapterException exception)
        {
            return UseCaseResults.Problem(detail: exception.Message, statusCode: 502, title: "Provider unavailable",
                extensions: new Dictionary<string, object?> { ["code"] = exception.Code });
        }
    }

    private static string? Selected(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(ProviderAccountConfiguration.AccountId, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
