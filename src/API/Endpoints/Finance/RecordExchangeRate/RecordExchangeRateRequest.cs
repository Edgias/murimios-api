namespace EdgIQ.MurimiOS.API.Endpoints.Finance.RecordExchangeRate;

public sealed record RecordExchangeRateRequest(Guid? Id, string BaseCurrency, string QuoteCurrency, decimal Rate,
    DateOnly EffectiveDate, string Source, Guid? SupersedesId, string? CorrectionReason);
