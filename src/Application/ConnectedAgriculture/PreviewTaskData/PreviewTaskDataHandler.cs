using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ConnectedAgriculture.PreviewTaskData;
using MachineryTaskFile = global::EdgIQ.MurimiOS.Domain.MachineryTaskFile.MachineryTaskFile;

/// <summary>Reads an imported task file and shows what applying it would record. Nothing is written.</summary>
public sealed class PreviewTaskDataHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, IsoXmlTaskDataPlanner planner)
    : IRequestHandler<PreviewTaskDataQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(PreviewTaskDataQuery message, CancellationToken cancellationToken)
    {
        MachineryTaskFile? file = await db.MachineryTaskFiles.AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == message.taskFileId, cancellationToken);
        if (file is null || !await scope.CanAccessFarmAsync(file.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        TaskDataPlan plan = await planner.PlanAsync(file, null, cancellationToken);
        return plan.Preview is { } preview
            ? UseCaseResults.Ok(preview)
            : UseCaseResults.UnprocessableEntity(new { code = plan.FailureCode, message = plan.FailureMessage });
    }
}
