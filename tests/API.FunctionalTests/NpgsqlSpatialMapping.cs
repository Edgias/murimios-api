using System.Runtime.CompilerServices;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;

internal static class NpgsqlSpatialMapping
{
    // Npgsql caches one data source per connection string and fixes its type mappings when
    // it is first built. Tests open raw connections with the same connection string the API
    // uses, so when such a test runs before any API host has started, the cached data source
    // lacks the NetTopologySuite mapping and every later geometry write fails with
    // "Writing values of type ... is not supported for parameters having NpgsqlDbType 'Geography'".
    // Register the mapping before any test code runs, as the API and Worker do at startup.
    [ModuleInitializer]
    internal static void Register()
    {
#pragma warning disable CS0618 // The API's connection-string routing needs the global mapper.
        NpgsqlConnection.GlobalTypeMapper.UseNetTopologySuite();
#pragma warning restore CS0618
    }
}
