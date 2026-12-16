using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Application.Common.Finance;

/// <summary>
/// Runs ledger calls with a current OAuth access token. When the ledger rejects the token (HTTP 401) the token
/// source is asked for one forced refresh and the call is retried once; a refused grant surfaces as the token
/// source's non-retriable reconnect-required failure.
/// </summary>
public static class AccountingLedgerSessions
{
    public static async Task<T> RunAsync<T>(IProviderAccessTokenSource tokens, Guid connectionId,
        Func<AccountingLedgerSession, Task<T>> call, CancellationToken cancellationToken)
    {
        OAuthAccess access = await tokens.GetAccessAsync(connectionId, cancellationToken);
        try
        {
            return await call(Session(access));
        }
        catch (ProviderAdapterException exception) when (exception.HttpStatusCode == 401)
        {
            access = await tokens.RefreshAfterUnauthorizedAsync(connectionId, access.AccessToken, cancellationToken);
            return await call(Session(access));
        }
    }

    private static AccountingLedgerSession Session(OAuthAccess access) =>
        new(access.ConnectionId, access.AccessToken, access.ConnectionConfigurationJson);
}
