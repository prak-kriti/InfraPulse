using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Fixtures;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Api.Controllers;

/// <summary>
/// Administration. Administrators have no access to complaint content (BR-37); they manage accounts, roles,
/// master data and policies, and review the identifier-only audit trail.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Roles = Roles.Administrator)]
public sealed class AdminController(AdminService admin, FixtureImporter importer, ICurrentUser currentUser, IConfiguration config) : ControllerBase
{
    [HttpGet("users")]
    public Task<PagedResult<UserDto>> Users([FromQuery] UserQuery q, CancellationToken ct) => admin.ListUsersAsync(q, ct);

    [HttpPost("users")]
    public async Task<ActionResult<UserDto>> CreateUser(CreateStaffRequest r, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await admin.CreateStaffAsync(r, ct));

    [HttpGet("users/{id:guid}")]
    public Task<UserDetailDto> UserDetail(Guid id, CancellationToken ct) => admin.GetUserDetailAsync(id, ct);

    [HttpPost("users/{id:guid}/sign-out-everywhere")]
    public async Task<IActionResult> SignOutEverywhere(Guid id, CancellationToken ct)
    {
        await admin.SignOutEverywhereAsync(id, ct);
        return NoContent();
    }

    [HttpPost("users/{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct)
    {
        await admin.UnlockAsync(id, ct);
        return NoContent();
    }

    [HttpPut("users/{id:guid}")]
    public Task<UserDto> UpdateUser(Guid id, UpdateUserRequest r, CancellationToken ct) => admin.UpdateUserAsync(id, r, ct);

    [HttpPut("users/{id:guid}/role")]
    public Task<UserDto> ChangeRole(Guid id, ChangeRoleRequest r, CancellationToken ct) => admin.ChangeRoleAsync(id, r, ct);

    [HttpPost("users/{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, AdminResetPasswordRequest r, CancellationToken ct)
    {
        await admin.ResetPasswordAsync(id, r, ct);
        return NoContent();
    }

    // Ticket routing: de-identified references only (BR-37).
    [HttpGet("tickets/dashboard")]
    public Task<AdminTicketDashboardDto> TicketDashboard(CancellationToken ct) => admin.GetTicketDashboardAsync(ct);

    [HttpGet("tickets")]
    public Task<PagedResult<AdminTicketDto>> Tickets([FromQuery] AdminTicketQuery q, CancellationToken ct) => admin.GetTicketsAsync(q, ct);

    [HttpPut("tickets/{id:guid}/handling-officer")]
    public async Task<IActionResult> AssignHandlingOfficer(Guid id, AssignHandlingOfficerRequest r, CancellationToken ct)
    {
        await admin.AssignHandlingOfficerAsync(id, r, ct);
        return NoContent();
    }

    [HttpPost("departments")]
    public Task<DepartmentDto> CreateDepartment(UpsertDepartmentRequest r, CancellationToken ct) => admin.UpsertDepartmentAsync(null, r, ct);

    [HttpPut("departments/{id:int}")]
    public Task<DepartmentDto> UpdateDepartment(int id, UpsertDepartmentRequest r, CancellationToken ct) => admin.UpsertDepartmentAsync(id, r, ct);

    [HttpPost("wards")]
    public Task<WardDto> CreateWard(UpsertWardRequest r, CancellationToken ct) => admin.UpsertWardAsync(null, r, ct);

    [HttpPut("wards/{id:int}")]
    public Task<WardDto> UpdateWard(int id, UpsertWardRequest r, CancellationToken ct) => admin.UpsertWardAsync(id, r, ct);

    [HttpPost("categories")]
    public Task<CategoryDto> CreateCategory(UpsertCategoryRequest r, CancellationToken ct) => admin.UpsertCategoryAsync(null, r, ct);

    [HttpPut("categories/{id:int}")]
    public Task<CategoryDto> UpdateCategory(int id, UpsertCategoryRequest r, CancellationToken ct) => admin.UpsertCategoryAsync(id, r, ct);

    [HttpGet("resolution-policies")]
    public Task<IReadOnlyList<ResolutionPolicyDto>> Policies(CancellationToken ct) => admin.GetPoliciesAsync(ct);

    [HttpPut("resolution-policies")]
    public Task<IReadOnlyList<ResolutionPolicyDto>> UpdatePolicies(List<ResolutionPolicyDto> policies, CancellationToken ct) => admin.UpdatePoliciesAsync(policies, ct);

    [HttpGet("audit")]
    public Task<PagedResult<AuditEventDto>> Audit([FromQuery] AuditQuery q, CancellationToken ct) => admin.QueryAuditAsync(q, ct);

    /// <summary>Imports an approved synthetic fixture pack. Disabled unless Fixtures:ImportEnabled is true.</summary>
    [HttpPost("fixtures/import")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ActionResult<FixtureImportResult>> ImportFixtures(IFormFile pack, [FromForm] string userPassword, CancellationToken ct)
    {
        if (!config.GetValue("Fixtures:ImportEnabled", false))
            throw new ForbiddenException("Fixture import is disabled in this environment.");
        using var reader = new StreamReader(pack.OpenReadStream());
        var parsed = FixtureImporter.Parse(await reader.ReadToEndAsync(ct));
        return await importer.ImportAsync(parsed, userPassword, currentUser.UserId, ct);
    }
}
