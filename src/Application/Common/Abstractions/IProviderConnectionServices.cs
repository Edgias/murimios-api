namespace EdgIQ.MurimiOS.Application.Common.Abstractions;

/// <summary>Lists the provider accounts (for John Deere, organisations) an OAuth connection can sync.</summary>
public interface IProviderAccountDirectory
{
    string ProviderCode { get; }
    Task<IReadOnlyList<ProviderAccount>> ListAccountsAsync(OAuthAccess access, CancellationToken cancellationToken);
}

/// <summary>
/// A provider account. <paramref name="IsConnected"/> is false when the user must still grant this application
/// access to the account on the provider's own site; <paramref name="ConnectUrl"/> is where they do that.
/// </summary>
public sealed record ProviderAccount(string Id, string Name, string? Type, bool IsConnected, string? ConnectUrl);

/// <summary>Sends an exported machine task file (ISOXML TASKDATA) to the provider for delivery to its machines.</summary>
public interface IMachineryTaskFileTransfer
{
    string ProviderCode { get; }
    Task<ProviderFileDelivery> SendAsync(OAuthAccess access, string fileName, byte[] content, CancellationToken cancellationToken);
}

public sealed record ProviderFileDelivery(string ExternalFileId, string? Location);

/// <summary>Connection configuration keys shared by OAuth providers that sync one selected account.</summary>
public static class ProviderAccountConfiguration
{
    public const string AccountId = "accountId";
    public const string AccountName = "accountName";
}
