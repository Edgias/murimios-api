using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.DownloadTaskData;
using MachineryTaskFile = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskFile;

/// <summary>Streams a platform-generated TASKDATA archive so it can be carried to the machine.</summary>
public sealed class DownloadTaskDataHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IMediaStorage storage, ITenantContext tenant)
    : IRequestHandler<DownloadTaskDataQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(DownloadTaskDataQuery message, CancellationToken cancellationToken)
    {
        MachineryTaskFile? file = await db.MachineryTaskFiles.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == message.taskFileId, cancellationToken);
        if (file is null || !await scope.CanAccessFarmAsync(file.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        if (file.Direction != MachineryTaskDirection.Export || file.Format != MachineryTaskFormat.IsoXml
            || !(file.ObjectKey.StartsWith($"{tenant.TenantId:N}/exports/", StringComparison.Ordinal)
                || file.ObjectKey.StartsWith($"tenants/{tenant.TenantId:N}/exports/", StringComparison.Ordinal)))
            return UseCaseResults.Conflict(new { code = "task_file_not_exported", message = "Only platform-generated ISOXML exports can be downloaded." });
        Stream stream;
        try { stream = await storage.OpenReadAsync(file.ObjectKey, cancellationToken); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        { return UseCaseResults.Conflict(new { code = "task_file_object_unavailable", message = "The export could not be read." }); }
        return UseCaseResults.File(stream, "application/zip", file.FileName);
    }
}
