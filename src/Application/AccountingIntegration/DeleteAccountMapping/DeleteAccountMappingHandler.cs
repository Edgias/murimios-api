using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.DeleteAccountMapping;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;

public sealed record DeleteAccountMappingCommand(Guid ConnectionId, Guid MappingId) : IRequest<UseCaseResult>;

/// <summary>Removes a mapping. Journals already prepared keep their lines; new journals will report the item as unmapped.</summary>
public sealed class DeleteAccountMappingHandler(IPlatformDbContext db, ITenantContext tenant, IRequestActorContext actor,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<DeleteAccountMappingCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(DeleteAccountMappingCommand message, CancellationToken cancellationToken)
    {
        AccountingAccountMapping? mapping = await db.AccountingAccountMappings.SingleOrDefaultAsync(x => x.Id == message.MappingId
            && x.ConnectionId == message.ConnectionId, cancellationToken);
        if (mapping is null) return UseCaseResults.NotFound();
        DateTimeOffset now = clock.GetUtcNow();
        db.AccountingAccountMappings.Remove(mapping);
        AccountingLedgerAccess.AddEvent(db, tenant, actor, nameof(AccountingAccountMapping), mapping.Id, null, "AccountMappingDeleted",
            "Accounting.AccountMappingDeleted", new { mapping.Id, mapping.ConnectionId, mapping.Kind, mapping.CostCentreId, mapping.Category }, now, context);
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.NoContent();
    }
}
