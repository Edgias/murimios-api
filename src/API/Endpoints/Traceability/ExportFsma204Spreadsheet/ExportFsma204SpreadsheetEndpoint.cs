using EdgIQ.MurimiOS.API.Infrastructure;
using EdgIQ.MurimiOS.Domain.TenantMembership;

namespace EdgIQ.MurimiOS.API.Endpoints.Traceability.ExportFsma204Spreadsheet;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ExportFsma204SpreadsheetEndpoint
{
    internal static void Map(IEndpointRouteBuilder trace)
    {
        trace.MapGet("/fsma-204/sortable-spreadsheet", async Task<IResult> (string? product, DateOnly? from, DateOnly? to, Guid? farmId,
                EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new global::EdgIQ.MurimiOS.Application.Traceability.ExportFsma204Spreadsheet.ExportFsma204SpreadsheetQuery(product, from, to, farmId), cancellationToken)).ToHttpResult())
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .RequireAuthorization(PlatformPermissions.TraceabilityRead);
    }
}
