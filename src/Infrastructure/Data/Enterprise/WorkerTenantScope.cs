using Npgsql;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;

/// <summary>
/// The tenants whose rows a background worker may process in one database. A tenant is processed only in
/// the database its active primary placement points at, so rows left in a migration source database after
/// cutover (kept for rollback) are never claimed again.
/// </summary>
public sealed class WorkerTenantScope
{
    private readonly HashSet<Guid>? only;
    private readonly HashSet<Guid>? except;

    private WorkerTenantScope(string databaseKey, Guid[]? onlyTenants, Guid[]? exceptTenants)
    {
        DatabaseKey = databaseKey;
        OnlyTenants = onlyTenants;
        ExceptTenants = exceptTenants;
        only = onlyTenants is null ? null : [.. onlyTenants];
        except = exceptTenants is null ? null : [.. exceptTenants];
    }

    public string DatabaseKey { get; }

    /// <summary>When set, only these tenants may be processed (a dedicated database).</summary>
    public Guid[]? OnlyTenants { get; }

    /// <summary>When set, these tenants must be skipped (the control database: tenants placed elsewhere).</summary>
    public Guid[]? ExceptTenants { get; }

    public bool Allows(Guid tenantId) =>
        (only is null || only.Contains(tenantId)) && (except is null || !except.Contains(tenantId));

    /// <summary>Every tenant in the database. Used only where no placement data applies, such as unit tests.</summary>
    public static WorkerTenantScope Unrestricted(string databaseKey) => new(databaseKey, null, null);

    internal static WorkerTenantScope Only(string databaseKey, Guid[] tenants) => new(databaseKey, tenants, null);

    internal static WorkerTenantScope Except(string databaseKey, Guid[] tenants) => new(databaseKey, null, tenants);

    /// <summary>Adds the scope as the trailing <c>p_only_tenants</c> and <c>p_except_tenants</c> arguments.</summary>
    public void AddParameters(NpgsqlParameterCollection parameters)
    {
        parameters.Add(new NpgsqlParameter<Guid[]?>("only_tenants", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid) { TypedValue = OnlyTenants });
        parameters.Add(new NpgsqlParameter<Guid[]?>("except_tenants", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid) { TypedValue = ExceptTenants });
    }
}

/// <summary>
/// Every tenant whose active primary placement is outside the control database, read from the control
/// database in one query. Tenants without such a placement live in the control database.
/// </summary>
public sealed class TenantPlacementSnapshot
{
    private readonly string controlDatabaseKey;
    private readonly Dictionary<string, Guid[]> tenantsByDatabase;
    private readonly Guid[] placedOutsideControl;

    public TenantPlacementSnapshot(string controlDatabaseKey, IEnumerable<KeyValuePair<Guid, string>> dedicatedPlacements)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(controlDatabaseKey);
        ArgumentNullException.ThrowIfNull(dedicatedPlacements);
        this.controlDatabaseKey = controlDatabaseKey;
        KeyValuePair<Guid, string>[] placements = [.. dedicatedPlacements
            .Where(x => !string.Equals(x.Value, controlDatabaseKey, StringComparison.OrdinalIgnoreCase))];
        placedOutsideControl = [.. placements.Select(x => x.Key).Distinct()];
        tenantsByDatabase = placements
            .GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.Select(y => y.Key).Distinct().ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The control database processes every tenant except those placed elsewhere; any other database
    /// processes only the tenants placed in it. Placements that name an unconfigured key match no database.
    /// </summary>
    public WorkerTenantScope ScopeFor(string databaseKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseKey);
        if (string.Equals(databaseKey, controlDatabaseKey, StringComparison.OrdinalIgnoreCase))
            return WorkerTenantScope.Except(databaseKey, placedOutsideControl);
        return WorkerTenantScope.Only(databaseKey,
            tenantsByDatabase.TryGetValue(databaseKey, out Guid[]? tenants) ? tenants : []);
    }
}

public interface ITenantPlacementDirectory
{
    Task<TenantPlacementSnapshot> LoadAsync(CancellationToken cancellationToken);
}

/// <summary>Reads active primary placements from the control database, the routing authority.</summary>
public sealed class PostgresTenantPlacementDirectory(TenantDatabaseRegistry registry) : ITenantPlacementDirectory
{
    public async Task<TenantPlacementSnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(registry.ControlConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "select tenant_id, database_key from enterprise.list_dedicated_tenant_placements(@control_key)", connection);
        command.Parameters.AddWithValue("control_key", registry.ControlDatabaseKey);
        var placements = new List<KeyValuePair<Guid, string>>();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            placements.Add(new KeyValuePair<Guid, string>(reader.GetGuid(0), reader.GetString(1)));
        return new TenantPlacementSnapshot(registry.ControlDatabaseKey, placements);
    }
}
