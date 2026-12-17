using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.ReconcileBilling;
using EdgIQ.MurimiOS.Application.Payments.RunDunning;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Worker;

/// <summary>
/// Runs dunning every <c>Payments:Dunning:PollMinutes</c> and the daily provider reconciliation after
/// <c>Payments:Reconciliation:HourUtc</c>. Billing lives in the control database; each tenant is handled in
/// its own scope. Runs are idempotent (one reconciliation per tenant and day), so several workers are safe.
/// </summary>
public sealed class BillingWorker(IServiceScopeFactory scopes, PaymentProviders providers, IOptions<PaymentOptions> options,
    TimeProvider time, ILogger<BillingWorker> logger) : BackgroundService
{
    private DateOnly? reconciledDate;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (providers.Active is null)
        {
            logger.LogInformation("Billing worker idle: no payment provider is configured.");
            return;
        }
        TimeSpan interval = TimeSpan.FromMinutes(options.Value.Dunning.PollMinutes);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Billing worker cycle failed.");
            }
            try
            {
                await Task.Delay(interval, time, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task RunCycleAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        foreach (Guid tenantId in await ListAsync((db, ct) => PaymentDirectory.TenantsWithDueDunningAsync(db, now, ct), cancellationToken))
            await ForTenantAsync(tenantId, (RunDunningCommand)new(), cancellationToken);

        BillingReconciliationOptions reconciliation = options.Value.Reconciliation;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (!reconciliation.Enabled || now.UtcDateTime.Hour < reconciliation.HourUtc || reconciledDate == today) return;
        string provider = providers.Active!.Name;
        foreach (Guid tenantId in await ListAsync((db, ct) => PaymentDirectory.TenantsBilledByAsync(db, provider, ct), cancellationToken))
            await ForTenantAsync(tenantId, new ReconcileBillingCommand(today), cancellationToken);
        reconciledDate = today;
    }

    private async Task<List<Guid>> ListAsync(Func<IPlatformDbContext, CancellationToken, Task<List<Guid>>> query, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        // No tenant is resolved, so the connection routes to the control database.
        return await query(scope.ServiceProvider.GetRequiredService<IPlatformDbContext>(), cancellationToken);
    }

    private async Task ForTenantAsync<TCommand>(Guid tenantId, TCommand command, CancellationToken cancellationToken)
        where TCommand : notnull
    {
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<WorkerTenantContext>().Resolve(tenantId);
            switch (command)
            {
                case RunDunningCommand dunning:
                    await scope.ServiceProvider.GetRequiredService<IRequestHandler<RunDunningCommand, RunDunningResult>>().Handle(dunning, cancellationToken);
                    break;
                case ReconcileBillingCommand reconcile:
                    await scope.ServiceProvider.GetRequiredService<IRequestHandler<ReconcileBillingCommand, ReconcileBillingResult>>().Handle(reconcile, cancellationToken);
                    break;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Billing job {Job} failed for tenant {TenantId}.", typeof(TCommand).Name, tenantId);
        }
    }
}
