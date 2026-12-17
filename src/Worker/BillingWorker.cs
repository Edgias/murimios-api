using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.PollPaymentRequests;
using EdgIQ.MurimiOS.Application.Payments.ReconcileBilling;
using EdgIQ.MurimiOS.Application.Payments.RunManagedRenewals;
using EdgIQ.MurimiOS.Application.Payments.RunDunning;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Worker;

/// <summary>
/// Each cycle runs dunning, MurimiOS-managed renewals and payment request polling (task 28), and once a day
/// after <c>Payments:Reconciliation:HourUtc</c> the provider reconciliation for each registered provider that
/// renews automatically. A cycle runs every <c>Payments:Dunning:PollMinutes</c>, or more often when a provider
/// declares a shorter status poll interval. Billing lives in the control database; each tenant is handled in
/// its own scope. Runs are idempotent (one reconciliation per tenant, provider and day), so several workers are safe.
/// </summary>
public sealed class BillingWorker(IServiceScopeFactory scopes, PaymentProviders providers, IOptions<PaymentOptions> options,
    TimeProvider time, ILogger<BillingWorker> logger) : BackgroundService
{
    private DateOnly? reconciledDate;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!providers.Any)
        {
            logger.LogInformation("Billing worker idle: no payment provider is configured.");
            return;
        }
        TimeSpan interval = CycleInterval();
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
        foreach (Guid tenantId in await ListAsync((db, ct) => PaymentDirectory.TenantsWithDueManagedRenewalsAsync(db, now, ct), cancellationToken))
            await ForTenantAsync(tenantId, new RunManagedRenewalsCommand(), cancellationToken);
        foreach (Guid tenantId in await ListAsync((db, ct) => PaymentDirectory.TenantsWithDuePaymentRequestsAsync(db, now, ct), cancellationToken))
            await ForTenantAsync(tenantId, new PollPaymentRequestsCommand(), cancellationToken);
        foreach (Guid tenantId in await ListAsync((db, ct) => PaymentDirectory.TenantsWithDueDunningAsync(db, now, ct), cancellationToken))
            await ForTenantAsync(tenantId, (RunDunningCommand)new(), cancellationToken);

        BillingReconciliationOptions reconciliation = options.Value.Reconciliation;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (!reconciliation.Enabled || now.UtcDateTime.Hour < reconciliation.HourUtc || reconciledDate == today) return;
        foreach (IPaymentProvider provider in providers.All.Where(x => x.Capabilities.AutomaticRecurring))
            foreach (Guid tenantId in await ListAsync((db, ct) => PaymentDirectory.TenantsBilledByAsync(db, provider.Name, ct), cancellationToken))
                await ForTenantAsync(tenantId, new ReconcileBillingCommand(today, provider.Name), cancellationToken);
        reconciledDate = today;
    }

    /// <summary>The dunning poll, shortened to the smallest status poll interval a registered provider declares.</summary>
    private TimeSpan CycleInterval()
    {
        TimeSpan interval = TimeSpan.FromMinutes(options.Value.Dunning.PollMinutes);
        foreach (IPaymentProvider provider in providers.All)
            if (provider.Capabilities.StatusPollInterval is { } poll && poll < interval) interval = poll;
        return interval;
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
                case RunManagedRenewalsCommand renewals:
                    await scope.ServiceProvider.GetRequiredService<IRequestHandler<RunManagedRenewalsCommand, RunManagedRenewalsResult>>().Handle(renewals, cancellationToken);
                    break;
                case PollPaymentRequestsCommand poll:
                    await scope.ServiceProvider.GetRequiredService<IRequestHandler<PollPaymentRequestsCommand, PollPaymentRequestsResult>>().Handle(poll, cancellationToken);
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
