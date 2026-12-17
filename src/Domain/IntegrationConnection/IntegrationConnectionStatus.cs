using EdgIQ.MurimiOS.Domain.Common;


using EdgIQ.MurimiOS.Domain.TenantRegionalSettings;
using EdgIQ.MurimiOS.Domain.ReferenceCatalogue;

namespace EdgIQ.MurimiOS.Domain.IntegrationConnection;
/// <summary>
/// Lifecycle of a provider connection. <see cref="NeedsReconnect"/> means the provider refused the stored OAuth grant
/// (revoked or expired refresh token); polling stops until a user completes the OAuth flow again.
/// </summary>
public enum IntegrationConnectionStatus { Draft = 1, Active = 2, Paused = 3, Disabled = 4, NeedsReconnect = 5 }
