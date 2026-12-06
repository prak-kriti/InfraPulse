using System.Security.Claims;
using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using InfraPulse.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Portal.Controllers;

public sealed class LoginViewModel
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}

[AllowAnonymous]
public sealed class AccountController(AuthService auth, IConfiguration config) : Controller
{
    [HttpGet]
    public IActionResult Login(string? returnUrl) => View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        try
        {
            var (user, role) = await auth.AuthenticateAsync(new LoginRequest(model.Email, model.Password), ct);
            if (role is not (Roles.Officer or Roles.FieldWorker or Roles.Administrator))
            {
                ModelState.AddModelError("", "The Operations Portal is available to municipal staff only (officers, field workers and administrators).");
                return View(model);
            }
            if (user.MustChangePassword)
            {
                ModelState.AddModelError("", "Please change your temporary password in the InfraPulse web app before using the portal.");
                return View(model);
            }

            await SignInAsync(user, role);
            return Url.IsLocalUrl(model.ReturnUrl) ? LocalRedirect(model.ReturnUrl!) : RedirectToAction("Index", "Home");
        }
        catch (UnauthorizedException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return View(model);
        }
    }

    /// <summary>
    /// Single sign-on from the web app: the SPA posts a single-use ticket issued by <c>POST /api/auth/portal-ticket</c>.
    /// The ticket itself is the proof (it is bound to the signed-in user, valid for 60 seconds and usable once), so
    /// this one action does not use the antiforgery token.
    /// </summary>
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Sso([FromForm] string? ticket, [FromForm] string? returnUrl, CancellationToken ct)
    {
        try
        {
            var (user, role) = await auth.RedeemPortalTicketAsync(ticket, ct);
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await SignInAsync(user, role);
            return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction("Index", "Home");
        }
        catch (UnauthorizedException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return View(nameof(Login), new LoginViewModel());
        }
    }

    private Task SignInAsync(Domain.Entities.ApplicationUser user, string role)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(AppClaims.Subject, user.Id.ToString()),
            new Claim(AppClaims.Role, role),
            new Claim(AppClaims.Name, user.FullName),
            new Claim(AppClaims.SecurityStamp, user.SecurityStamp ?? ""),
        ], CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.Name, AppClaims.Role);
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        // In unified mode go back to the web app; otherwise to the local sign-in page.
        return config["Portal:WebsiteUrl"] is { Length: > 0 } website ? Redirect(website) : RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied() => View();

}

/// <summary>The signed-in staff member's own profile.</summary>
[Authorize]
public sealed class ProfileController(AuthService auth, ICurrentUser currentUser) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await auth.GetMyProfileAsync(currentUser.UserId, ct));

    [HttpPost]
    public async Task<IActionResult> Index(string fullName, string? phoneNumber, CancellationToken ct)
    {
        try
        {
            await auth.UpdateMyProfileAsync(currentUser.UserId, new UpdateProfileRequest(fullName, phoneNumber), ct);
            TempData["Success"] = "Profile saved. Your new name shows after you next sign in.";
        }
        catch (ValidationException ex)
        {
            TempData["Error"] = string.Join(" ", ex.Errors.SelectMany(e => e.Value));
        }
        return RedirectToAction(nameof(Index));
    }
}

[Authorize]
public sealed class HomeController : Controller
{
    public IActionResult Index() =>
        User.IsInRole(Roles.Administrator) ? RedirectToAction("Tickets", "Admin")
        : User.IsInRole(Roles.FieldWorker) ? RedirectToAction("Index", "Work")
        : RedirectToAction("Index", "Operations");

    [AllowAnonymous]
    public IActionResult Error() => View();
}
