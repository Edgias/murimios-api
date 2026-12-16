using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Livestock;
using LivestockDispatchPurpose = global::EdgIQ.MurimiOS.Domain.LivestockDispatch.LivestockDispatchPurpose;
using LivestockSubjectKind = global::EdgIQ.MurimiOS.Domain.LivestockSubject.LivestockSubjectKind;
using LivestockTreatment = global::EdgIQ.MurimiOS.Domain.LivestockTreatment.LivestockTreatment;

public sealed record LivestockWithdrawalHold(Guid TreatmentId, DateTimeOffset HoldUntil);

/// <summary>
/// Medicine withdrawal holds that apply to a livestock subject at a point in time. An individual inherits
/// treatments given to a group while it was a member; a group is held by treatments of its members at that
/// time. Slaughter and sale use meat holds, milk collection uses milk holds, movement is never held.
/// </summary>
public static class LivestockWithdrawalHolds
{
    public static async Task<LivestockWithdrawalHold[]> ActiveAsync(
        IPlatformDbContext db,
        Guid subjectId,
        LivestockDispatchPurpose purpose,
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        if (purpose == LivestockDispatchPurpose.Movement) return [];
        LivestockSubjectKind? kind = await db.LivestockSubjects.Where(x => x.Id == subjectId)
            .Select(x => (LivestockSubjectKind?)x.Kind).SingleOrDefaultAsync(cancellationToken);
        if (kind is null) return [];

        IQueryable<LivestockTreatment> relevant = db.LivestockTreatments.Where(x => x.SubjectId == subjectId);
        if (kind == LivestockSubjectKind.Individual)
        {
            IQueryable<LivestockTreatment> inherited =
                from treatment in db.LivestockTreatments
                join membership in db.LivestockGroupMemberships on treatment.SubjectId equals membership.GroupId
                where membership.MemberSubjectId == subjectId
                    && treatment.AdministeredAt >= membership.JoinedAt
                    && (membership.LeftAt == null || treatment.AdministeredAt <= membership.LeftAt)
                select treatment;
            relevant = relevant.Concat(inherited);
        }
        else
        {
            IQueryable<LivestockTreatment> memberTreatments =
                from treatment in db.LivestockTreatments
                join membership in db.LivestockGroupMemberships on treatment.SubjectId equals membership.MemberSubjectId
                where membership.GroupId == subjectId
                    && membership.JoinedAt <= at
                    && (membership.LeftAt == null || membership.LeftAt > at)
                select treatment;
            relevant = relevant.Concat(memberTreatments);
        }

        return purpose is LivestockDispatchPurpose.Slaughter or LivestockDispatchPurpose.Sale
            ? await relevant.Where(x => x.MeatHoldUntil > at).Distinct()
                .Select(x => new LivestockWithdrawalHold(x.Id, x.MeatHoldUntil!.Value)).ToArrayAsync(cancellationToken)
            : await relevant.Where(x => x.MilkHoldUntil > at).Distinct()
                .Select(x => new LivestockWithdrawalHold(x.Id, x.MilkHoldUntil!.Value)).ToArrayAsync(cancellationToken);
    }
}
