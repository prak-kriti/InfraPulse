using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Fixtures;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Portal.Controllers;

/// <summary>Printable reports for officers (department-scoped; print styles hide navigation).</summary>
[Authorize(Roles = Roles.Officer)]
public sealed class ReportsController(OfficerService officer, InsightsService insights, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Overdue(CancellationToken ct)
    {
        ViewData["GeneratedAt"] = clock.GetUtcNow();
        return View(await officer.GetQueueAsync(new OfficerQueueQuery(Overdue: true, PageSize: 100), ct));
    }

    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        ViewData["GeneratedAt"] = clock.GetUtcNow();
        return View(await insights.GetAnalyticsAsync(ct));
    }
}

public sealed record UsersViewModel(PagedResult<UserDto> Page, UserQuery Query, LookupsDto Lookups);

public sealed record TicketsViewModel(
    AdminTicketDashboardDto Dashboard, PagedResult<AdminTicketDto> Page, AdminTicketQuery Query, LookupsDto Lookups, IReadOnlyList<UserDto> Officers);

/// <summary>
/// Administrator views: de-identified ticket dashboard and routing, identifier-only audit viewer, de-identified summary and synthetic fixture import.
/// No complaint content is reachable from here (BR-37).
/// </summary>
[Authorize(Roles = Roles.Administrator)]
public sealed class AdminController(
    AdminService admin, InsightsService insights, LookupService lookups, FixtureImporter importer, ICurrentUser currentUser, IConfiguration config) : Controller
{
    public async Task<IActionResult> Tickets([FromQuery] AdminTicketQuery query, CancellationToken ct)
    {
        var officers = await admin.ListUsersAsync(new UserQuery(Role: Roles.Officer, PageSize: 100), ct);
        return View(new TicketsViewModel(
            await admin.GetTicketDashboardAsync(ct), await admin.GetTicketsAsync(query, ct), query,
            await lookups.GetAsync(false, ct), officers.Items.Where(o => o.IsActive).ToList()));
    }

    // ---------------------------------------------------------------- accounts

    public async Task<IActionResult> Users([FromQuery] UserQuery query, CancellationToken ct) =>
        View(new UsersViewModel(await admin.ListUsersAsync(query, ct), query, await lookups.GetAsync(true, ct)));

    /// <summary>Creates an officer, field-worker or administrator account with a one-time temporary password.</summary>
    [HttpPost]
    public async Task<IActionResult> CreateUser(string fullName, string email, string role, int? departmentId, CancellationToken ct)
    {
        try
        {
            var temp = TemporaryPassword.Create();
            var user = await admin.CreateStaffAsync(new CreateStaffRequest(fullName, email, role, departmentId, temp), ct);
            TempData["Success"] = $"Account created for {user.FullName}. Temporary password (shown once, give it to them securely): {temp}";
            return RedirectToAction(nameof(UserDetails), new { id = user.Id });
        }
        catch (AppException ex)
        {
            TempData["Error"] = Describe(ex);
            return RedirectToAction(nameof(Users));
        }
    }

    public async Task<IActionResult> UserDetails(Guid id, CancellationToken ct)
    {
        try
        {
            ViewData["Lookups"] = await lookups.GetAsync(true, ct);
            return View(await admin.GetUserDetailAsync(id, ct));
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    public Task<IActionResult> UpdateUser(Guid id, string fullName, int? departmentId, bool isActive, CancellationToken ct) =>
        UserAction(id, isActive ? "Account saved." : "Account saved and deactivated; the user has been signed out.",
            () => admin.UpdateUserAsync(id, new UpdateUserRequest(fullName, departmentId, isActive), ct));

    [HttpPost]
    public Task<IActionResult> ChangeRole(Guid id, string role, int? departmentId, CancellationToken ct) =>
        UserAction(id, "Role changed; the user has been signed out.", () => admin.ChangeRoleAsync(id, new ChangeRoleRequest(role, departmentId), ct));

    [HttpPost]
    public async Task<IActionResult> ResetUserPassword(Guid id, CancellationToken ct)
    {
        var temp = TemporaryPassword.Create();
        return await UserAction(id, $"Password reset. New temporary password (shown once): {temp}",
            () => admin.ResetPasswordAsync(id, new AdminResetPasswordRequest(temp), ct));
    }

    [HttpPost]
    public Task<IActionResult> SignOutEverywhere(Guid id, CancellationToken ct) =>
        UserAction(id, "All sessions of this account have been ended.", () => admin.SignOutEverywhereAsync(id, ct));

    [HttpPost]
    public Task<IActionResult> Unlock(Guid id, CancellationToken ct) =>
        UserAction(id, "Account unlocked.", () => admin.UnlockAsync(id, ct));

    private async Task<IActionResult> UserAction(Guid id, string success, Func<Task> action)
    {
        try
        {
            await action();
            TempData["Success"] = success;
        }
        catch (AppException ex)
        {
            TempData["Error"] = Describe(ex);
        }
        return RedirectToAction(nameof(UserDetails), new { id });
    }

    private static string Describe(AppException ex) => ex is ValidationException v
        ? string.Join(" ", v.Errors.SelectMany(e => e.Value))
        : ex.Message;

    [HttpPost]
    public async Task<IActionResult> RouteTicket(Guid id, Guid officerId, string? returnUrl, CancellationToken ct)
    {
        try
        {
            await admin.AssignHandlingOfficerAsync(id, new AssignHandlingOfficerRequest(officerId), ct);
            TempData["Success"] = "Ticket routed to the handling officer.";
        }
        catch (AppException ex)
        {
            TempData["Error"] = ex is ValidationException v ? string.Join(" ", v.Errors.SelectMany(e => e.Value)) : ex.Message;
        }
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Tickets));
    }

    public async Task<IActionResult> Audit([FromQuery] AuditQuery query, CancellationToken ct)
    {
        ViewData["Query"] = query;
        return View(await admin.QueryAuditAsync(query, ct));
    }

    public async Task<IActionResult> Summary(CancellationToken ct) => View(await insights.GetAnalyticsAsync(ct));

    [HttpGet]
    public IActionResult Fixtures()
    {
        ViewData["Enabled"] = config.GetValue("Fixtures:ImportEnabled", false);
        return View();
    }

    [HttpPost]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<IActionResult> Fixtures(IFormFile? pack, string? userPassword, CancellationToken ct)
    {
        ViewData["Enabled"] = config.GetValue("Fixtures:ImportEnabled", false);
        if (!(bool)ViewData["Enabled"]!)
        {
            TempData["Error"] = "Fixture import is disabled in this environment.";
            return View();
        }
        if (pack is null || pack.Length == 0)
        {
            TempData["Error"] = "Choose a fixture pack (.json) to import.";
            return View();
        }
        try
        {
            using var reader = new StreamReader(pack.OpenReadStream());
            var parsed = FixtureImporter.Parse(await reader.ReadToEndAsync(ct));
            var result = await importer.ImportAsync(parsed, userPassword ?? "", currentUser.UserId, ct);
            return View("FixturesResult", result);
        }
        catch (ValidationException ex)
        {
            TempData["Error"] = string.Join(" ", ex.Errors.SelectMany(e => e.Value));
            return View();
        }
    }
}
