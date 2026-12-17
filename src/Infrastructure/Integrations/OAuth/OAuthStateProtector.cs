using System.Security.Cryptography;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.AspNetCore.DataProtection;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;

/// <summary>Authenticated, encrypted, time-limited OAuth state using ASP.NET Core Data Protection.</summary>
public sealed class OAuthStateProtector(IDataProtectionProvider provider) : IOAuthStateProtector
{
    private readonly ITimeLimitedDataProtector protector = provider.CreateProtector("MurimiOS.OAuthState.v1").ToTimeLimitedDataProtector();

    public TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(15);

    public string Protect(OAuthState state) => protector.Protect(JsonSerializer.Serialize(state), Lifetime);

    public OAuthState? Unprotect(string protectedState)
    {
        if (string.IsNullOrWhiteSpace(protectedState) || protectedState.Length > 4_000) return null;
        try { return JsonSerializer.Deserialize<OAuthState>(protector.Unprotect(protectedState)); }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException) { return null; }
    }
}
