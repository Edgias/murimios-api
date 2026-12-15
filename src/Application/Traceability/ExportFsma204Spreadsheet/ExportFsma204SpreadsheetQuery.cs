using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Traceability.ExportFsma204Spreadsheet;

/// <summary>Exports the FSMA 204 electronic sortable spreadsheet for one product and date range.</summary>
public sealed record ExportFsma204SpreadsheetQuery(string? product, DateOnly? from, DateOnly? to, Guid? farmId) : IRequest<UseCaseResult>;
