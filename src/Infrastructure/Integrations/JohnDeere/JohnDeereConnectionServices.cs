using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;

/// <summary>Lists the Deere organisations the signed-in user can share, and whether each is connected to this application.</summary>
public sealed class JohnDeereAccountDirectory(JohnDeereApiClient client) : IProviderAccountDirectory
{
    public string ProviderCode => JohnDeereOptions.ProviderCode;

    public async Task<IReadOnlyList<ProviderAccount>> ListAccountsAsync(OAuthAccess access, CancellationToken cancellationToken)
    {
        JohnDeereSession session = await client.OpenAsync(access.ConnectionId, 10, cancellationToken);
        var accounts = new List<ProviderAccount>();
        Uri? next = JohnDeereLinks.Combine(session.Options.ApiBaseUrl, "organizations");
        try
        {
            while (next is not null)
            {
                JsonElement page = await session.GetJsonAsync(next, "organization list", cancellationToken);
                foreach (JsonElement organization in JohnDeereLinks.Values(page))
                {
                    if (JohnDeereMapping.Text(organization, "id") is not { } id) continue;
                    // Deere adds a "connections" link while the organisation has not been shared with this application.
                    string? connect = JohnDeereLinks.Link(organization, "connections");
                    accounts.Add(new ProviderAccount(id, JohnDeereMapping.Text(organization, "name") ?? id, JohnDeereMapping.Text(organization, "type"),
                        connect is null, connect ?? JohnDeereLinks.Link(organization, "manage_connections")));
                }
                next = JohnDeereLinks.Link(page, "nextPage") is { } link ? new Uri(link) : null;
            }
        }
        catch (JohnDeereBudgetExhaustedException) { }
        return accounts;
    }
}

/// <summary>
/// Sends an exported ISOXML TASKDATA archive to the selected organisation's Files, from where Deere's wireless data
/// transfer delivers it to machines (work plan import in Operations Center).
/// </summary>
public sealed class JohnDeereTaskFileTransfer(JohnDeereApiClient client) : IMachineryTaskFileTransfer
{
    public string ProviderCode => JohnDeereOptions.ProviderCode;

    public async Task<ProviderFileDelivery> SendAsync(OAuthAccess access, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        JsonElement configuration = ProviderJson.Object(access.ConnectionConfigurationJson, "connection configuration");
        string organization = configuration.String(ProviderAccountConfiguration.AccountId) ?? throw new ProviderAdapterException(
            "john_deere_organization_missing", "Choose the John Deere organisation for this connection first.", false);
        JohnDeereSession session = await client.OpenAsync(access.ConnectionId, 4, cancellationToken);
        return await session.UploadFileAsync(organization, DeereFileName(fileName), content, cancellationToken);
    }

    /// <summary>Deere file names are 5-69 characters of letters, digits, spaces and ".,-_".</summary>
    internal static string DeereFileName(string fileName)
    {
        string text = string.Concat(fileName.Where(x => char.IsLetterOrDigit(x) || x is '.' or ',' or '-' or '_' or ' ')).Trim();
        if (text.Length > 69) text = text[..65] + ".zip";
        return text.Length < 5 ? $"MurimiOS-{text}.zip" : text;
    }
}
