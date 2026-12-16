namespace EdgIQ.MurimiOS.Application.Finance.RecordExchangeRate;

public sealed record ExchangeRateResponse(Guid Id, string BaseCurrency, string QuoteCurrency, decimal Rate,
    DateOnly EffectiveDate, string Source, DateTimeOffset RecordedAt, string RecordedBy, Guid? SupersedesId,
    Guid? SupersededById, string? CorrectionReason, bool IsCurrent);
