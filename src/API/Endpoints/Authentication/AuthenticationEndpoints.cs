using System.Security.Claims;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.API.Infrastructure;
using EdgIQ.MurimiOS.API.Infrastructure.Access;
using EdgIQ.MurimiOS.API.Infrastructure.Tenancy;
using EdgIQ.MurimiOS.API.Endpoints.SaasControlPlane;
using EdgIQ.MurimiOS.Application.Common.Authentication;

namespace EdgIQ.MurimiOS.API.Endpoints.Authentication;
using App = global::EdgIQ.MurimiOS.Application.Authentication;

/// <summary>
/// MurimiOS's own sign-in (ASP.NET Core Identity). These routes are tenant-free: users are global and
/// select a tenant per request with <c>X-Tenant-Id</c>. See docs/authentication.md for the PWA flow.
/// </summary>
public static class AuthenticationEndpoints
{
    public static void MapAuthenticationEndpoints(RouteGroupBuilder api)
    {
        RouteGroupBuilder auth = api.MapGroup("/auth").WithTags("Authentication");

        auth.MapPost("/register", async Task<IResult> (RegisterAccountRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.Register.RegisterCommand(request.Email, request.Password, request.DisplayName), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/confirm-email", async Task<IResult> (AccountTokenRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.ConfirmEmail.ConfirmEmailCommand(request.Token), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/confirm-email/resend", async Task<IResult> (AccountEmailRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.ResendConfirmation.ResendConfirmationCommand(request.Email), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/sign-in", async Task<IResult> (SignInRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.SignIn.SignInCommand(request.Email, request.Password, request.TwoFactorCode, request.RecoveryCode), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/refresh", async Task<IResult> (RefreshTokenRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.Refresh.RefreshCommand(request.RefreshToken), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/sign-out", async Task<IResult> (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.SignOut.SignOutCommand(Subject(user), user.FindFirst(AccountClaimTypes.SessionId)?.Value), ct)).ToHttpResult());
        auth.MapPost("/password/forgot", async Task<IResult> (AccountEmailRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.ForgotPassword.ForgotPasswordCommand(request.Email), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/password/reset", async Task<IResult> (ResetPasswordRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.ResetPassword.ResetPasswordCommand(request.Token, request.NewPassword), ct)).ToHttpResult()).AllowAnonymous();
        auth.MapPost("/password/change", async Task<IResult> (ChangePasswordRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.ChangePassword.ChangePasswordCommand(Subject(user), request.CurrentPassword, request.NewPassword), ct)).ToHttpResult());
        auth.MapGet("/mfa", async Task<IResult> (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.GetMfa.GetMfaQuery(Subject(user)), ct)).ToHttpResult());
        auth.MapPost("/mfa/totp", async Task<IResult> (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.EnrolTotp.EnrolTotpCommand(Subject(user)), ct)).ToHttpResult());
        auth.MapPost("/mfa/totp/verify", async Task<IResult> (TotpCodeRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.VerifyTotp.VerifyTotpCommand(Subject(user), request.Code), ct)).ToHttpResult());
        auth.MapPost("/mfa/recovery-codes", async Task<IResult> (TotpCodeRequest request, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.RecoveryCodes.RegenerateRecoveryCodesCommand(Subject(user), request.Code), ct)).ToHttpResult());
        auth.MapPost("/tenant-owner-invitations", async Task<IResult> (InviteTenantOwnerRequest request, HttpContext http, ISender sender,
            IdentitySecurityOptions security, IWebHostEnvironment environment, CancellationToken ct) =>
        {
            if (!IdentitySecurityMiddleware.SatisfiesMfa(http.User, security, environment))
                return Results.Json(new { code = "mfa_required", message = "Multi-factor authentication is required for write operations." }, statusCode: StatusCodes.Status403Forbidden);
            return (await sender.Send(new App.InviteTenantOwner.InviteTenantOwnerCommand(request.TenantId, request.Email, request.DisplayName, Subject(http.User)), ct)).ToHttpResult();
        }).RequireAuthorization(SaasControlPlaneEndpoints.PlatformOperatorPolicy);
    }

    private static string Subject(ClaimsPrincipal user) =>
        user.FindFirst(AccountClaimTypes.Subject)?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? string.Empty;
}

public sealed record RegisterAccountRequest(string Email, string Password, string DisplayName);
public sealed record AccountTokenRequest(string Token);
public sealed record AccountEmailRequest(string Email);
public sealed record SignInRequest(string Email, string Password, string? TwoFactorCode, string? RecoveryCode);
public sealed record RefreshTokenRequest(string RefreshToken);
public sealed record ResetPasswordRequest(string Token, string NewPassword);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record TotpCodeRequest(string Code);
public sealed record InviteTenantOwnerRequest(Guid TenantId, string Email, string DisplayName);
