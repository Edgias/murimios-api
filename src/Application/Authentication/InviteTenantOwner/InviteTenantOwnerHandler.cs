using System.Text.Json;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.InviteTenantOwner;
using MembershipStatus = global::EdgIQ.MurimiOS.Domain.TenantMembership.MembershipStatus;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using SecurityEvent = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEvent;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;
using TenantMembership = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantMembership;
using TenantRole = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantRole;

/// <summary>
/// Binds the first owner to a tenant that a platform operator provisioned with <c>POST /api/v1/saas/account</c>.
/// Creates the account when the address is new (no password yet), an active Owner membership keyed by the
/// account subject, and an invitation email whose link sets the password and confirms the address.
/// </summary>
public sealed record InviteTenantOwnerCommand(Guid TenantId, string Email, string DisplayName, string OperatorSubject) : IRequest<UseCaseResult>;

public sealed class InviteTenantOwnerHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    INotificationPayloadProtector protector, IOptions<NotificationLinkOptions> links, UseCaseContext context) : IRequestHandler<InviteTenantOwnerCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(InviteTenantOwnerCommand message, CancellationToken cancellationToken)
    {
        if (message.TenantId == Guid.Empty || AccountTenant.IsReserved(message.TenantId))
            return AccountMail.Error(400, "tenant_invalid", "A provisioned tenant id is required.");
        if (!links.Value.IsConfigured) return AccountMail.LinksNotConfigured();
        tenant.Resolve(message.TenantId);
        string tenantName;
        using (routing.EnterControlPlane())
        {
            string? name = await db.TenantAccounts.Select(x => x.DisplayName).SingleOrDefaultAsync(cancellationToken);
            if (name is null) return AccountMail.Error(409, "tenant_account_missing", "Provision the tenant's SaaS account before inviting its owner.");
            tenantName = name;
        }

        AccountInvitation invitation;
        try { invitation = await accounts.InviteAsync(message.Email, message.DisplayName, cancellationToken); }
        catch (ArgumentException e) { return AccountMail.Error(400, "invitation_invalid", e.Message); }
        string subject = invitation.User.Subject;

        TenantMembership? membership = await db.TenantMemberships.SingleOrDefaultAsync(x => x.ExternalSubject == subject, cancellationToken);
        bool otherOwner = await db.TenantMemberships.AnyAsync(x => x.ExternalSubject != subject && x.Role == TenantRole.Owner
            && x.Status == MembershipStatus.Active, cancellationToken);
        if (otherOwner) return AccountMail.Error(409, "tenant_has_owner", "This tenant already has an active owner; they can invite more people.");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool membershipCreated = membership is null;
        if (membership is null)
        {
            membership = new TenantMembership(Guid.NewGuid(), subject, invitation.User.DisplayName, invitation.User.Email, TenantRole.Owner, MembershipStatus.Active);
            db.TenantMemberships.Add(membership);
            db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), message.TenantId, "Access.MembershipCreated", JsonSerializer.Serialize(new
            {
                membership.Id, membership.ExternalSubject, membership.Role, membership.Status, membership.ScopeOrganisationNodeId, PermissionGrants = Array.Empty<string>()
            }), now));
        }
        else if (membership.Role != TenantRole.Owner || membership.Status != MembershipStatus.Active)
            membership.UpdateAccess(TenantRole.Owner, MembershipStatus.Active, null);

        // An account that already has a password gets a plain sign-in link; a new one gets a set-password link.
        AccountLink link = invitation.SetPasswordLink ?? new AccountLink(invitation.User, "", now.AddDays(30));
        string path = invitation.SetPasswordLink is null ? links.Value.AccountSignInPath : links.Value.AccountInvitationPath;
        AccountMail.Enqueue(db, protector, links.Value, message.TenantId, NotificationTemplateKeys.AccountInvitation, path, link,
            new Dictionary<string, string> { ["tenantName"] = tenantName }, membership.Id);
        await db.SaveChangesAsync(cancellationToken);
        using (routing.EnterControlPlane())
        {
            db.SecurityEvents.Add(new SecurityEvent(Guid.NewGuid(), "TenantOwnerInvited", SecurityEventOutcome.Succeeded, subject, null, null, now,
                string.IsNullOrWhiteSpace(context.User.CorrelationId) ? Guid.NewGuid().ToString("N") : context.User.CorrelationId,
                AccountSecurityLog.HashOptional(context.User.RemoteAddress?.ToString()), AccountSecurityLog.HashOptional(context.User.Header("User-Agent")),
                JsonSerializer.Serialize(new { invitedBy = message.OperatorSubject, membershipId = membership.Id, accountCreated = invitation.Created })));
            await db.SaveChangesAsync(cancellationToken);
        }
        return UseCaseResults.Created($"/api/v1/access/memberships/{membership.Id}", new
        {
            membershipId = membership.Id, subject, accountCreated = invitation.Created, membershipCreated,
            passwordSetupEmailSent = invitation.SetPasswordLink is not null
        });
    }
}
