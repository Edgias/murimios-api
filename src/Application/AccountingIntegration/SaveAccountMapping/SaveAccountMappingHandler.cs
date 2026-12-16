using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.SaveAccountMapping;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingMappingKind = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingMappingKind;
using CostCentre = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentre;

public sealed record SaveAccountMappingRequest(AccountingMappingKind Kind, Guid? CostCentreId, string? Category, string ExternalAccountId);

public sealed record SaveAccountMappingCommand(Guid ConnectionId, SaveAccountMappingRequest Request) : IRequest<UseCaseResult>;

/// <summary>Creates or replaces the mapping for one cost centre, category or the clearing side; the target must be an active ledger account.</summary>
public sealed class SaveAccountMappingHandler(IPlatformDbContext db, IEnumerable<IAccountingLedgerClient> clients,
    IProviderAccessTokenSource tokens, IOrganisationScopeAccess scope, ITenantContext tenant, IRequestActorContext actor,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<SaveAccountMappingCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(SaveAccountMappingCommand message, CancellationToken cancellationToken)
    {
        SaveAccountMappingRequest request = message.Request;
        if (!Enum.IsDefined(request.Kind) || string.IsNullOrWhiteSpace(request.ExternalAccountId))
            return AccountingLedgerAccess.Error("account_mapping_invalid", "A mapping kind and ledger account id are required.", 400);
        (LedgerConnection? ledger, UseCaseResult? error) = await AccountingLedgerAccess.FindAsync(db, clients, message.ConnectionId, true, cancellationToken);
        if (ledger is null) return error!;
        if (request.Kind == AccountingMappingKind.CostCentre)
        {
            CostCentre? centre = request.CostCentreId is { } centreId
                ? await db.CostCentres.AsNoTracking().SingleOrDefaultAsync(x => x.Id == centreId, cancellationToken) : null;
            if (centre is null || !await scope.CanAccessFarmAsync(centre.FarmId, cancellationToken))
                return AccountingLedgerAccess.Error("account_mapping_cost_centre_invalid", "Select a cost centre you can access.", 400);
        }
        AccountingLedgerAccount? account;
        try
        {
            IReadOnlyList<AccountingLedgerAccount> accounts = await AccountingLedgerSessions.RunAsync(tokens, ledger.Connection.Id,
                session => ledger.Client.ListAccountsAsync(session, cancellationToken), cancellationToken);
            account = accounts.FirstOrDefault(x => x.Id == request.ExternalAccountId.Trim());
        }
        catch (ProviderAdapterException exception) { return AccountingLedgerAccess.Failure(exception); }
        if (account is not { Active: true })
            return AccountingLedgerAccess.Error("account_mapping_account_invalid", "The ledger account does not exist or is inactive.", 422);

        DateTimeOffset now = clock.GetUtcNow();
        AccountingAccountMapping candidate;
        try
        {
            candidate = new AccountingAccountMapping(Guid.NewGuid(), ledger.Connection.Id, request.Kind, request.CostCentreId,
                request.Category, account.Id, account.Name, account.AccountType, now, actor.Subject);
        }
        catch (ArgumentException exception) { return AccountingLedgerAccess.Error("account_mapping_invalid", exception.Message, 400); }
        AccountingAccountMapping? existing = await db.AccountingAccountMappings.SingleOrDefaultAsync(x => x.ConnectionId == ledger.Connection.Id
            && x.Kind == candidate.Kind && x.MappingKey == candidate.MappingKey, cancellationToken);
        bool created = existing is null;
        if (existing is null) db.AccountingAccountMappings.Add(candidate);
        else existing.Remap(account.Id, account.Name, account.AccountType, now, actor.Subject);
        AccountingAccountMapping saved = existing ?? candidate;
        AccountingLedgerAccess.AddEvent(db, tenant, actor, nameof(AccountingAccountMapping), saved.Id, null,
            created ? "AccountMappingCreated" : "AccountMappingChanged", "Accounting.AccountMappingSaved",
            new { saved.Id, saved.ConnectionId, saved.Kind, saved.CostCentreId, saved.Category, saved.ExternalAccountId, saved.ExternalAccountName }, now, context);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return AccountingLedgerAccess.Error("account_mapping_conflict", "The mapping changed concurrently; retry.", 409); }
        return created
            ? UseCaseResults.Created($"/api/v1/integrations/accounting/connections/{saved.ConnectionId}/mappings/{saved.Id}", AccountMappingResponse.From(saved))
            : UseCaseResults.Ok(AccountMappingResponse.From(saved));
    }
}
