using System.Diagnostics;
using EdgIQ.MurimiOS.Application.Common.Observability;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;

/// <summary>The outcome of one worker polling cycle across every configured tenant database.</summary>
public sealed record TenantDatabaseCycleResult(int Processed, IReadOnlyList<string> FailedDatabaseKeys);

/// <summary>
/// Yields one worker store per database key configured in <see cref="TenantDatabaseRegistry"/>.
/// Stores are created on first use and cached for the lifetime of the host. A key that is not
/// configured fails closed, and a failure in one database never stops the others in a cycle.
/// </summary>
public sealed class TenantDatabaseStores<TStore> : IAsyncDisposable where TStore : class
{
    private readonly TenantDatabaseRegistry registry;
    private readonly Func<string, TStore> factory;
    private readonly TimeProvider timeProvider;
    private readonly Dictionary<string, TStore> stores = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> failedUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock gate = new();

    public TenantDatabaseStores(TenantDatabaseRegistry registry, Func<string, TStore> factory, TimeProvider? timeProvider = null)
    {
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        this.timeProvider = timeProvider ?? TimeProvider.System;
        DatabaseKeys = [registry.ControlDatabaseKey, .. registry.DatabaseKeys
            .Where(key => !string.Equals(key, registry.ControlDatabaseKey, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Every configured key, control database first, then the others in ordinal order.</summary>
    public IReadOnlyList<string> DatabaseKeys { get; }

    public string ControlDatabaseKey => registry.ControlDatabaseKey;

    /// <summary>Returns the cached store for a configured key, creating it on first use.</summary>
    public TStore Get(string databaseKey)
    {
        if (!registry.Contains(databaseKey))
            throw new InvalidOperationException($"Tenant database key '{databaseKey}' is not configured on this host.");
        lock (gate)
        {
            if (stores.TryGetValue(databaseKey, out TStore? existing)) return existing;
            TStore created = factory(registry.GetConnectionString(databaseKey))
                ?? throw new InvalidOperationException($"The store factory returned no store for tenant database key '{databaseKey}'.");
            stores[databaseKey] = created;
            return created;
        }
    }

    /// <summary>Returns the cached store for the control database.</summary>
    public TStore GetControlStore() => Get(registry.ControlDatabaseKey);

    /// <summary>
    /// Runs one unit of work against every configured database. A database whose previous attempt
    /// failed is skipped until <paramref name="failureBackoff"/> has passed. Failures are logged and
    /// counted with the database key, never the connection string.
    /// </summary>
    public async Task<TenantDatabaseCycleResult> ForEachDatabaseAsync(
        string workerName,
        Func<string, TStore, CancellationToken, Task<int>> work,
        TimeSpan failureBackoff,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workerName);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(logger);
        int processed = 0;
        List<string>? failed = null;
        foreach (string databaseKey in DatabaseKeys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsBackingOff(databaseKey)) continue;
            using Activity? activity = PlatformDiagnostics.Activities.StartActivity($"{workerName}.database_cycle");
            activity?.SetTag("murimios.worker", workerName);
            activity?.SetTag("murimios.database.key", databaseKey);
            try
            {
                int count = await work(databaseKey, Get(databaseKey), cancellationToken);
                processed += count;
                activity?.SetTag("murimios.worker.items", count);
                activity?.SetStatus(ActivityStatusCode.Ok);
                lock (gate) failedUntil.Remove(databaseKey);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                (failed ??= []).Add(databaseKey);
                lock (gate) failedUntil[databaseKey] = timeProvider.GetUtcNow().Add(failureBackoff);
                activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
                PlatformDiagnostics.WorkerDatabaseCycleFailures.Add(1,
                    new KeyValuePair<string, object?>("murimios.worker", workerName),
                    new KeyValuePair<string, object?>("murimios.database.key", databaseKey));
                logger.LogError(exception, "{Worker} cycle failed for tenant database {DatabaseKey}.", workerName, databaseKey);
            }
        }
        return new TenantDatabaseCycleResult(processed, failed ?? (IReadOnlyList<string>)[]);
    }

    private bool IsBackingOff(string databaseKey)
    {
        lock (gate)
            return failedUntil.TryGetValue(databaseKey, out DateTimeOffset until) && until > timeProvider.GetUtcNow();
    }

    public async ValueTask DisposeAsync()
    {
        TStore[] created;
        lock (gate)
        {
            created = [.. stores.Values];
            stores.Clear();
        }
        foreach (TStore store in created)
        {
            if (store is IAsyncDisposable asyncDisposable) await asyncDisposable.DisposeAsync();
            else if (store is IDisposable disposable) disposable.Dispose();
        }
    }
}
