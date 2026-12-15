using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Finance.ListExchangeRates;
using CurrencyCode = global::EdgIQ.MurimiOS.Domain.Common.CurrencyCode;
using ExchangeRate = global::EdgIQ.MurimiOS.Domain.ExchangeRate.ExchangeRate;

public sealed class ListExchangeRatesHandler(IPlatformDbContext db) : IRequestHandler<ListExchangeRatesQuery, UseCaseResult>
{
    private const int MaximumRows = 1_000;

    public async Task<UseCaseResult> Handle(ListExchangeRatesQuery message, CancellationToken cancellationToken)
    {
        IQueryable<ExchangeRate> query = db.ExchangeRates.AsNoTracking();
        try
        {
            if (message.baseCurrency is not null)
            {
                string code = new CurrencyCode(message.baseCurrency).Value;
                query = query.Where(x => x.BaseCurrency == code);
            }
            if (message.quoteCurrency is not null)
            {
                string code = new CurrencyCode(message.quoteCurrency).Value;
                query = query.Where(x => x.QuoteCurrency == code);
            }
        }
        catch (ArgumentException ex) { return UseCaseResults.BadRequest(new { code = "currency_invalid", message = ex.Message }); }
        if (message.from is { } from) query = query.Where(x => x.EffectiveDate >= from);
        if (message.to is { } to) query = query.Where(x => x.EffectiveDate <= to);
        if (!message.includeSuperseded) query = query.Where(x => x.SupersededById == null);
        ExchangeRate[] rows = await query.OrderBy(x => x.BaseCurrency).ThenBy(x => x.QuoteCurrency)
            .ThenByDescending(x => x.EffectiveDate).ThenByDescending(x => x.RecordedAt).ThenBy(x => x.Id)
            .Take(MaximumRows).ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(rows.Select(x => new ExchangeRateResponse(x.Id, x.BaseCurrency, x.QuoteCurrency, x.Rate,
            x.EffectiveDate, x.Source, x.RecordedAt, x.RecordedBy, x.SupersedesId, x.SupersededById,
            x.CorrectionReason, x.IsCurrent)).ToArray());
    }
}
