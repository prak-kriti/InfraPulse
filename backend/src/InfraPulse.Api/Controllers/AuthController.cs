using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace InfraPulse.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(AuthService auth, ICurrentUser currentUser, IConfiguration config) : ControllerBase
{
    public const string RefreshCookie = "ip_refresh";

    [HttpPost("register")]
    [AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken ct)
        => Issue(await auth.RegisterAsync(request, ct), StatusCodes.Status201Created);

    [HttpPost("login")]
    [AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
        => Issue(await auth.LoginAsync(request, ct));

    /// <summary>Rotates the HttpOnly refresh cookie and returns a new short-lived access token.</summary>
    [HttpPost("refresh")]
    [AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken ct)
    {
        try
        {
            return Issue(await auth.RefreshAsync(Request.Cookies[RefreshCookie], ct));
        }
        catch (UnauthorizedException)
        {
            ClearCookie();
            throw;
        }
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(currentUser.IsAuthenticated ? currentUser.UserId : null, Request.Cookies[RefreshCookie], ct);
        ClearCookie();
        // One app: signing out of the web app also ends the Operations Portal session served under /portal.
        Response.Cookies.Delete("ip_portal", new CookieOptions { Path = "/portal", Secure = config.GetValue("Auth:SecureCookies", true), SameSite = SameSiteMode.Strict, HttpOnly = true });
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public Task<UserProfileDto> Me(CancellationToken ct) => auth.GetProfileAsync(currentUser.UserId, ct);

    [HttpPost("change-password")]
    [Authorize]
    public async Task<ActionResult<AuthResponse>> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
        => Issue(await auth.ChangePasswordAsync(currentUser.UserId, request, ct));

    /// <summary>Single-use, 60-second ticket that signs municipal staff into the Operations Portal.</summary>
    [HttpPost("portal-ticket")]
    [Authorize(Roles = Roles.Officer + "," + Roles.FieldWorker + "," + Roles.Administrator)]
    public Task<PortalTicketDto> PortalTicket(CancellationToken ct) => auth.CreatePortalTicketAsync(currentUser.UserId, ct);

    [HttpPost("forgot-password")]
    [AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request, ct);
        return Accepted(new { message = "If an account exists for that email, reset instructions have been sent." });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, ct);
        return NoContent();
    }

    private ObjectResult Issue(AuthResult result, int status = StatusCodes.Status200OK)
    {
        Response.Cookies.Append(RefreshCookie, result.RefreshToken, CookieOptions(result.RefreshExpiresAt));
        Response.Headers.CacheControl = "no-store";
        return StatusCode(status, result.Response);
    }

    private void ClearCookie() => Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));

    private CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = config.GetValue("Auth:SecureCookies", true),
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth",
        Expires = expires,
        IsEssential = true,
    };
}
