using System.Diagnostics;
using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Finance.RecordExchangeRate;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using CorrectionRecord = global::EdgIQ.MurimiOS.Domain.CorrectionRecord.CorrectionRecord;
using CurrencyCode = global::EdgIQ.MurimiOS.Domain.Common.CurrencyCode;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

/// <summary>
/// Records a tenant-wide exchange rate. Rates apply to every consolidation in the tenant, so only a
/// member whose scope is the whole tenant may record one. A correction names the rate it supersedes.
/// </summary>
public sealed class RecordExchangeRateHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IRequestActorContext actor,
    ITenantContext tenant, TimeProvider clock, UseCaseContext context) : IRequestHandler<RecordExchangeRateCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(RecordExchangeRateCommand message, CancellationToken cancellationToken)
    {
        RecordExchangeRateRequest request = message.request;
        if (!(await scope.ResolveAsync(cancellationToken)).IsUnrestricted) return UseCaseResults.Forbid();
        string baseCurrency, quoteCurrency;
        try { baseCurrency = new CurrencyCode(request.BaseCurrency).Value; quoteCurrency = new CurrencyCode(request.QuoteCurrency).Value; }
        catch (ArgumentException ex) { return Bad("currency_invalid", ex.Message); }

        ExchangeRate? superseded = null;
        if (request.SupersedesId is { } supersedesId)
        {
            superseded = await db.ExchangeRates.SingleOrDefaultAsync(x => x.Id == supersedesId, cancellationToken);
            if (superseded is null) return UseCaseResults.NotFound();
            if (superseded.SupersededById is not null)
                return Conflict("exchange_rate_already_superseded", "This exchange rate has already been superseded.");
            if (string.IsNullOrWhiteSpace(request.CorrectionReason))
                return Bad("correction_reason_required", "A correction reason is required when superseding a rate.");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(request.CorrectionReason))
                return Bad("exchange_rate_invalid", "A correction reason is only accepted when superseding a rate.");
            bool exists = await db.ExchangeRates.AnyAsync(x => x.BaseCurrency == baseCurrency && x.QuoteCurrency == quoteCurrency
                && x.EffectiveDate == request.EffectiveDate && x.SupersededById == null, cancellationToken);
            if (exists)
                return Conflict("exchange_rate_exists",
                    "A current rate already exists for this currency pair and date; supersede it to correct it.");
        }

        Guid id = request.Id is { } value && value != Guid.Empty ? value : Guid.NewGuid();
        DateTimeOffset now = clock.GetUtcNow();
        try
        {
            var rate = new ExchangeRate(id, baseCurrency, quoteCurrency, request.Rate, request.EffectiveDate,
                request.Source, now, actor.Subject, request.SupersedesId);
            db.ExchangeRates.Add(rate);
            if (superseded is not null)
            {
                superseded.Supersede(rate, request.CorrectionReason!);
                db.CorrectionRecords.Add(new CorrectionRecord(Guid.NewGuid(), typeof(ExchangeRate).FullName!,
                    superseded.Id, rate.Id, request.CorrectionReason!, now, actor.Subject));
            }
            ExchangeRateResponse response = ToResponse(rate);
            string json = JsonSerializer.Serialize(new { Rate = response, SupersededRateId = superseded?.Id });
            db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
                superseded is null ? "ExchangeRateRecorded" : "ExchangeRateCorrected", nameof(ExchangeRate), id, null,
                actor.ScopeOrganisationNodeId, json, Activity.Current?.TraceId.ToString() ?? context.User.CorrelationId));
            db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId,
                superseded is null ? "Finance.ExchangeRateRecorded" : "Finance.ExchangeRateCorrected", json, now));
            await db.SaveChangesAsync(cancellationToken);
            return UseCaseResults.Created($"/api/v1/finance/exchange-rates/{id}", response);
        }
        catch (ArgumentException ex) { return Bad("exchange_rate_invalid", ex.Message); }
        catch (InvalidOperationException ex) { return Conflict("exchange_rate_conflict", ex.Message); }
        catch (DbUpdateException) { return Conflict("exchange_rate_conflict", "The exchange rate conflicts with an existing record."); }
    }

    internal static ExchangeRateResponse ToResponse(ExchangeRate x) => new(x.Id, x.BaseCurrency, x.QuoteCurrency, x.Rate,
        x.EffectiveDate, x.Source, x.RecordedAt, x.RecordedBy, x.SupersedesId, x.SupersededById, x.CorrectionReason, x.IsCurrent);

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
