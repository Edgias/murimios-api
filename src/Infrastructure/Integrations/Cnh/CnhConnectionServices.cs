using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;

/// <summary>
/// Lists the FieldOps companies the signed-in user can access. Access is granted by the company administrator
/// inviting the user with the Farm Manager title, so every listed company is already usable by this application.
/// </summary>
public sealed class CnhAccountDirectory(CnhApiClient client) : IProviderAccountDirectory
{
    public string ProviderCode => CnhOptions.ProviderCode;

    public async Task<IReadOnlyList<ProviderAccount>> ListAccountsAsync(OAuthAccess access, CancellationToken cancellationToken)
    {
        CnhSession session = await client.OpenAsync(access.ConnectionId, 2, cancellationToken);
        JsonElement page = await session.GetJsonAsync(session.Url("companies"), "company list", cancellationToken);
        return CnhMapping.Items(page, "companies")
            .Select(company => CnhMapping.Text(company, "id") is { } id
                ? new ProviderAccount(id, CnhMapping.Text(company, "companyName") ?? CnhMapping.Text(company, "name") ?? id, "company", true, null)
                : null)
            .OfType<ProviderAccount>().ToArray();
    }
}

/// <summary>
/// Uploads an exported ISOXML TASKDATA archive to the selected company's FieldOps files. CNH keeps ISOXML uploads
/// in the "Uploaded" state until a user processes the file in the FieldOps portal and sends it to a vehicle;
/// the API's direct send-to-vehicle route accepts only shapefile prescriptions, which MurimiOS does not produce.
/// </summary>
public sealed class CnhTaskFileTransfer(CnhApiClient client) : IMachineryTaskFileTransfer
{
    public const string IsoXmlFileType = "ISOXML";

    public string ProviderCode => CnhOptions.ProviderCode;

    public async Task<ProviderFileDelivery> SendAsync(OAuthAccess access, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        JsonElement configuration = ProviderJson.Object(access.ConnectionConfigurationJson, "connection configuration");
        string company = configuration.String(ProviderAccountConfiguration.AccountId) ?? throw new ProviderAdapterException(
            "cnh_company_missing", "Choose the CNH FieldOps company for this connection first.", false);
        CnhSession session = await client.OpenAsync(access.ConnectionId, 3, cancellationToken);
        return await session.UploadFileAsync(company, ZipName(fileName), IsoXmlFileType, content, cancellationToken);
    }

    /// <summary>CNH accepts .zip uploads; keep letters, digits and ".,-_ " and make sure the name ends in .zip.</summary>
    internal static string ZipName(string fileName)
    {
        string text = string.Concat(fileName.Where(x => char.IsLetterOrDigit(x) || x is '.' or ',' or '-' or '_' or ' ')).Trim();
        if (!text.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) text += ".zip";
        if (text.Length > 100) text = text[..96] + ".zip";
        return text.Length <= 4 ? "MurimiOS-taskdata.zip" : text;
    }
}
