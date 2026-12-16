using EdgIQ.MurimiOS.API.Infrastructure;
using EdgIQ.MurimiOS.Application.ConnectedAgriculture.ApplyTaskData;
using EdgIQ.MurimiOS.Application.ConnectedAgriculture.DownloadTaskData;
using EdgIQ.MurimiOS.Application.ConnectedAgriculture.ExportTaskData;
using EdgIQ.MurimiOS.Application.ConnectedAgriculture.PreviewTaskData;
namespace EdgIQ.MurimiOS.API.Endpoints.ConnectedAgriculture.TaskData;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

/// <summary>ISOXML TASKDATA preview and apply (machine to platform) and export (platform to machine).</summary>
internal static class TaskDataEndpoints
{
    internal static void Map(IEndpointRouteBuilder connected)
    {
        connected.MapGet("/task-files/{taskFileId:guid}/isoxml-preview", async Task<IResult> (Guid taskFileId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new PreviewTaskDataQuery(taskFileId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.ConnectedAgricultureRead);
        connected.MapPost("/task-files/{taskFileId:guid}/isoxml-apply", async Task<IResult> (Guid taskFileId, ApplyTaskDataRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new ApplyTaskDataCommand(taskFileId, request), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.ConnectedAgricultureManage);
        connected.MapPost("/work-orders/{workOrderId:guid}/isoxml-export", async Task<IResult> (Guid workOrderId, ExportTaskDataRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new ExportTaskDataCommand(workOrderId, request), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.ConnectedAgricultureManage);
        connected.MapGet("/task-files/{taskFileId:guid}/isoxml-export", async Task<IResult> (Guid taskFileId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new DownloadTaskDataQuery(taskFileId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.ConnectedAgricultureRead);
    }
}
