using EdgIQ.MurimiOS.Infrastructure.Integrations;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using EdgIQ.MurimiOS.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Worker;
using ClaimedDerivedMedia = global::EdgIQ.MurimiOS.Infrastructure.Integrations.ClaimedDerivedMedia;
using IConnectedDataLifecycleStore = global::EdgIQ.MurimiOS.Infrastructure.Integrations.IConnectedDataLifecycleStore;
using IMediaStorage = global::EdgIQ.MurimiOS.Application.Common.Abstractions.IMediaStorage;

public sealed class ConnectedDataLifecycleOptions
{
    public bool Enabled { get; set; } = true;
    public int PartitionYearsAhead { get; set; } = 3;
    public int PartitionCheckMinutes { get; set; } = 360;
    public int DeletionBatchSize { get; set; } = 25;
    public int DeletionLockSeconds { get; set; } = 300;
    public int MaximumDeletionAttempts { get; set; } = 8;
    public int PollMilliseconds { get; set; } = 5_000;

    public void Validate()
    {
        if (PartitionYearsAhead is < 1 or > 10 || PartitionCheckMinutes is < 5 or > 10_080
            || DeletionBatchSize is < 1 or > 500 || DeletionLockSeconds is < 30 or > 7_200
            || MaximumDeletionAttempts is < 1 or > 20 || PollMilliseconds is < 250 or > 300_000)
            throw new InvalidOperationException("Connected-data lifecycle configuration is invalid.");
    }
}

public sealed class ConnectedDataLifecycleWorker(
    TenantDatabaseStores<IConnectedDataLifecycleStore> stores,
    ITenantPlacementDirectory placements,
    TenantDatabaseRouteResolver routes,
    IMediaStorage mediaStorage,
    TimeProvider timeProvider,
    IOptions<ConnectedDataLifecycleOptions> configuredOptions,
    ILogger<ConnectedDataLifecycleWorker> logger) : BackgroundService
{
    private readonly ConnectedDataLifecycleOptions options = configuredOptions.Value;
    private readonly Dictionary<string, DateTimeOffset> nextPartitionCheck = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            logger.LogInformation("Connected-data lifecycle maintenance is disabled.");
            return;
        }

        TimeSpan pollDelay = TimeSpan.FromMilliseconds(options.PollMilliseconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                TenantPlacementSnapshot snapshot = await placements.LoadAsync(stoppingToken);
                await stores.ForEachDatabaseAsync("connected_data_lifecycle",
                    (databaseKey, store, ct) => RunDatabaseCycleAsync(databaseKey, store, snapshot.ScopeFor(databaseKey), ct),
                    pollDelay, logger, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Connected-data lifecycle iteration failed.");
            }

            await Task.Delay(pollDelay, timeProvider, stoppingToken);
        }
    }

    private async Task<int> RunDatabaseCycleAsync(string databaseKey, IConnectedDataLifecycleStore store,
        WorkerTenantScope scope, CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        // Partitions belong to the database, not to a tenant, so every database maintains its own.
        if (!nextPartitionCheck.TryGetValue(databaseKey, out DateTimeOffset dueAt) || now >= dueAt)
        {
            int partitionResult = await store.EnsureFuturePartitionsAsync(now, options.PartitionYearsAhead, cancellationToken);
            if (partitionResult < 0)
                logger.LogError("Connected-data partition maintenance recorded {FailureCount} failed partition creations in database {DatabaseKey}. Inspect connected.partition_maintenance_runs.", -partitionResult, databaseKey);
            else if (partitionResult > 0)
                logger.LogInformation("Created {Count} connected-data partitions in database {DatabaseKey}.", partitionResult, databaseKey);
            nextPartitionCheck[databaseKey] = now.AddMinutes(options.PartitionCheckMinutes);
        }

        int processed = 0;
        while (processed < options.DeletionBatchSize)
        {
            ClaimedDerivedMedia? claimed = await store.ClaimDerivedMediaAsync(Guid.NewGuid(), now,
                options.DeletionLockSeconds, options.MaximumDeletionAttempts, scope, cancellationToken);
            if (claimed is null) break;
            // Media objects are shared by every database; deleting one for a stale source row would break the placed copy.
            if (!await routes.IsPlacedInAsync(claimed.TenantId, databaseKey, cancellationToken))
            {
                logger.LogWarning("Derived-media deletion {AssetId} was claimed in database {DatabaseKey}, which no longer holds the tenant's primary placement; leaving it for rollback.",
                    claimed.AssetId, databaseKey);
                break;
            }
            await DeleteAsync(store, claimed, cancellationToken);
            processed++;
        }
        if (processed > 0) logger.LogInformation("Processed {Count} derived-media deletions in database {DatabaseKey}.", processed, databaseKey);
        return processed;
    }

    private async Task DeleteAsync(IConnectedDataLifecycleStore store, ClaimedDerivedMedia claimed,
        CancellationToken cancellationToken)
    {
        try
        {
            await mediaStorage.DeleteDerivedAsync(claimed.TenantId, claimed.ObjectKey, cancellationToken);
            int completed = await store.CompleteDerivedMediaAsync(claimed.AssetId, claimed.LeaseId,
                timeProvider.GetUtcNow(), cancellationToken);
            if (completed != 1) throw new InvalidOperationException("The derived-media deletion lease was lost.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await store.FailDerivedMediaAsync(claimed.AssetId, claimed.LeaseId, timeProvider.GetUtcNow(),
                exception.Message, cancellationToken);
            logger.LogWarning(exception, "Derived-media deletion {AssetId} failed on attempt {Attempt}.",
                claimed.AssetId, claimed.Attempt);
        }
    }
}
