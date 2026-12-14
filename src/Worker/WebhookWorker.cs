using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging;
using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Worker;
using WebhookDispatcherOptions = global::EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging.WebhookDispatcherOptions;
using WebhookDispatcher = global::EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging.WebhookDispatcher;

public sealed class WebhookWorker(WebhookDispatcher dispatcher, TenantDatabaseStores<IWebhookStore> stores,
    IOptions<WebhookDispatcherOptions> options, ILogger<WebhookWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Guid workerId = Guid.NewGuid();
        TimeSpan idleDelay = TimeSpan.FromMilliseconds(options.Value.PollMilliseconds);
        logger.LogInformation("Webhook worker {WorkerId} started for {DatabaseCount} tenant database(s).", workerId, stores.DatabaseKeys.Count);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                TenantDatabaseCycleResult cycle = await stores.ForEachDatabaseAsync("webhook",
                    (_, store, ct) => dispatcher.DispatchBatchAsync(store, workerId, ct), idleDelay, logger, stoppingToken);
                if (cycle.Processed == 0) await Task.Delay(idleDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "Webhook worker loop failed."); await Task.Delay(idleDelay, stoppingToken); }
        }
    }
}
