using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Application.Services;

/// <summary>
/// Administration of accounts, roles, master data and resolution policies.
/// Administrators have no operational issue access (BR-37): nothing here returns complaint content.
/// </summary>
public sealed class AdminService(
    IAppDbContext db,
    UserManager<ApplicationUser> userManager,
    AuthService authService,
    ICurrentUser currentUser,
    IAuditLog audit,
    TimeProvider clock)
{
    // ---------------------------------------------------------------- users

    public async Task<PagedResult<UserDto>> ListUsersAsync(UserQuery q, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var now = clock.GetUtcNow();
        var query = db.Users.AsNoTracking().Select(u => new
        {
            User = u,
            Role = (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == u.Id select r.Name).FirstOrDefault(),
        });

        if (!string.IsNullOrWhiteSpace(q.Role)) query = query.Where(x => x.Role == q.Role);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            query = query.Where(x => x.User.FullName.Contains(term) || x.User.Email!.Contains(term));
        }

        return await query.OrderBy(x => x.User.FullName)
            .Select(x => new UserDto(x.User.Id, x.User.FullName, x.User.Email!, x.Role ?? "", x.User.DepartmentId,
                x.User.Department != null ? x.User.Department.Name : null, x.User.IsActive, x.User.MustChangePassword,
                x.User.LockoutEnd != null && x.User.LockoutEnd > now, x.User.CreatedAt))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }

    public async Task<UserDto> CreateStaffAsync(CreateStaffRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        new Validator()
            .Required("fullName", r.FullName, 100, 2)
            .Email("email", r.Email)
            .Required("temporaryPassword", r.TemporaryPassword, 128)
            .Must(r.Role is Roles.Officer or Roles.FieldWorker or Roles.Administrator, "role", "Staff role must be Officer, FieldWorker or Administrator.")
            .ThrowIfInvalid();
        await ValidateDepartmentForRoleAsync(r.Role, r.DepartmentId, ct);

        if (await userManager.FindByEmailAsync(r.Email.Trim()) is not null)
            throw ValidationException.For("email", "An account with this email already exists.");

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = r.Email.Trim(),
            Email = r.Email.Trim(),
            EmailConfirmed = true,
            FullName = r.FullName.Trim(),
            DepartmentId = Roles.RequiresDepartment(r.Role) ? r.DepartmentId : null,
            MustChangePassword = true,
            CreatedAt = clock.GetUtcNow(),
        };
        AuthService.ThrowIfFailed(await userManager.CreateAsync(user, r.TemporaryPassword), "temporaryPassword");
        AuthService.ThrowIfFailed(await userManager.AddToRoleAsync(user, r.Role), "role");

        await audit.WriteAsync(AuditEvents.UserCreated, currentUser.UserId, currentUser.Role, "User", user.Id.ToString(), new { role = r.Role }, ct);
        return await GetUserAsync(user.Id, ct);
    }

    public async Task<UserDto> UpdateUserAsync(Guid id, UpdateUserRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        new Validator().Required("fullName", r.FullName, 100, 2).ThrowIfInvalid();
        var user = await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException();
        var role = (await userManager.GetRolesAsync(user)).SingleOrDefault() ?? "";

        if (id == currentUser.UserId && !r.IsActive)
            throw new ConflictException("You cannot deactivate your own account.", "self_modification");
        if (!r.IsActive && role == Roles.Administrator)
            await EnsureAnotherActiveAdminAsync(id, ct);
        await ValidateDepartmentForRoleAsync(role, r.DepartmentId, ct);

        var departmentChanged = user.DepartmentId != (Roles.RequiresDepartment(role) ? r.DepartmentId : null);
        if (departmentChanged && role == Roles.FieldWorker && await HasActiveAssignmentsAsync(id, ct))
            throw new ConflictException("Reassign this worker's active assignments before changing their department.", "has_active_work");

        var deactivating = user.IsActive && !r.IsActive;
        user.FullName = r.FullName.Trim();
        user.DepartmentId = Roles.RequiresDepartment(role) ? r.DepartmentId : null;
        user.IsActive = r.IsActive;
        AuthService.ThrowIfFailed(await userManager.UpdateAsync(user), "user");

        if ((deactivating || departmentChanged) && role == Roles.Officer)
            await ReleaseHandledTicketsAsync(id, ct);

        if (deactivating || departmentChanged)
        {
            // Invalidate outstanding access tokens (security stamp is checked per request) and refresh tokens.
            await userManager.UpdateSecurityStampAsync(user);
            await authService.RevokeAllForUserAsync(id, deactivating ? "deactivated" : "department_changed", ct);
        }

        await audit.WriteAsync(AuditEvents.UserUpdated, currentUser.UserId, currentUser.Role, "User", id.ToString(),
            new { isActive = r.IsActive, departmentId = user.DepartmentId }, ct);
        return await GetUserAsync(id, ct);
    }

    public async Task<UserDto> ChangeRoleAsync(Guid id, ChangeRoleRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        if (!Roles.All.Contains(r.Role)) throw ValidationException.For("role", "Unknown role.");
        if (id == currentUser.UserId) throw new ConflictException("You cannot change your own role.", "self_modification");

        var user = await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException();
        var current = await userManager.GetRolesAsync(user);
        if (current.Count == 1 && current[0] == r.Role && user.DepartmentId == r.DepartmentId)
            return await GetUserAsync(id, ct);

        await ValidateDepartmentForRoleAsync(r.Role, r.DepartmentId, ct);
        if (current.Contains(Roles.Administrator) && r.Role != Roles.Administrator)
            await EnsureAnotherActiveAdminAsync(id, ct);
        if (current.Contains(Roles.FieldWorker) && await HasActiveAssignmentsAsync(id, ct))
            throw new ConflictException("Reassign this worker's active assignments before changing their role.", "has_active_work");

        if (current.Contains(Roles.Officer))
            await ReleaseHandledTicketsAsync(id, ct);

        AuthService.ThrowIfFailed(await userManager.RemoveFromRolesAsync(user, current), "role");
        AuthService.ThrowIfFailed(await userManager.AddToRoleAsync(user, r.Role), "role");
        user.DepartmentId = Roles.RequiresDepartment(r.Role) ? r.DepartmentId : null;
        AuthService.ThrowIfFailed(await userManager.UpdateAsync(user), "user");
        await userManager.UpdateSecurityStampAsync(user);
        await authService.RevokeAllForUserAsync(id, "role_changed", ct);

        await audit.WriteAsync(AuditEvents.RoleChanged, currentUser.UserId, currentUser.Role, "User", id.ToString(),
            new { from = string.Join(",", current), to = r.Role }, ct);
        return await GetUserAsync(id, ct);
    }

    public async Task ResetPasswordAsync(Guid id, AdminResetPasswordRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        new Validator().Required("temporaryPassword", r.TemporaryPassword, 128).ThrowIfInvalid();
        var user = await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException();

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        AuthService.ThrowIfFailed(await userManager.ResetPasswordAsync(user, token, r.TemporaryPassword), "temporaryPassword");
        user.MustChangePassword = true;
        await userManager.UpdateAsync(user);
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        await authService.RevokeAllForUserAsync(id, "admin_reset", ct);
        await audit.WriteAsync(AuditEvents.AdminPasswordReset, currentUser.UserId, currentUser.Role, "User", id.ToString(), ct: ct);
    }

    /// <summary>Full account view for monitoring one user (any role).</summary>
    public async Task<UserDetailDto> GetUserDetailAsync(Guid id, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException();
        var dto = await GetUserAsync(id, ct);
        var now = clock.GetUtcNow();
        var since = now.AddDays(-30);
        var idText = id.ToString();

        var lastSignIn = await db.AuditEvents.Where(e => e.ActorId == id && e.EventType == AuditEvents.LoginSucceeded)
            .MaxAsync(e => (DateTimeOffset?)e.OccurredAt, ct);
        var sessions = await db.RefreshTokens.CountAsync(t => t.UserId == id && t.RevokedAt == null && t.ExpiresAt > now, ct);

        // De-identified workload counts only (no complaint content: BR-37).
        List<CountItem> workload = dto.Role switch
        {
            Roles.Citizen =>
            [
                new("Complaints submitted", await db.Complaints.CountAsync(c => c.CitizenId == id, ct)),
                new("Open complaints", await db.Complaints.Where(c => c.CitizenId == id).CountAsync(Projections.Open(), ct)),
            ],
            Roles.Officer =>
            [
                new("Open tickets handled", await db.Complaints.Where(c => c.HandlingOfficerId == id).CountAsync(Projections.Open(), ct)),
                new("Citizen calls (30 days)", await db.CitizenCalls.CountAsync(k => k.OfficerId == id && k.CalledAt >= since, ct)),
                new("Actions (30 days)", await db.AuditEvents.CountAsync(e => e.ActorId == id && e.EventType.StartsWith("complaint.") && e.OccurredAt >= since, ct)),
            ],
            Roles.FieldWorker =>
            [
                new("Active assignments", await db.Assignments.Where(a => a.WorkerId == id).CountAsync(Projections.ActiveAssignment(), ct)),
                new("Completed (30 days)", await db.Assignments.CountAsync(a => a.WorkerId == id && a.Status == AssignmentStatus.Completed && a.ReviewedAt >= since, ct)),
                new("Declined (all time)", await db.Assignments.CountAsync(a => a.WorkerId == id && a.Status == AssignmentStatus.Declined, ct)),
            ],
            _ =>
            [
                new("Accounts created", await db.AuditEvents.CountAsync(e => e.ActorId == id && e.EventType == AuditEvents.UserCreated, ct)),
                new("Admin actions (30 days)", await db.AuditEvents.CountAsync(e => e.ActorId == id && e.EventType.StartsWith("admin.") && e.OccurredAt >= since, ct)),
            ],
        };

        // Things this user did, plus things done to this account. Only event type, entity type and time are shown.
        var activity = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == id || (e.EntityType == "User" && e.EntityId == idText))
            .OrderByDescending(e => e.Id).Take(25)
            .Select(e => new AccountEventDto(e.EventType, e.EntityType, e.ActorRole, e.ActorId == id, e.OccurredAt))
            .ToListAsync(ct);

        return new UserDetailDto(dto, user.PhoneNumber, lastSignIn, user.AccessFailedCount,
            user.LockoutEnd is { } end && end > now ? end : null, sessions, workload, activity);
    }

    /// <summary>Ends every session of the account immediately (web app, API tokens and Portal).</summary>
    public async Task SignOutEverywhereAsync(Guid id, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var user = await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException();
        await userManager.UpdateSecurityStampAsync(user); // invalidates access tokens and Portal cookies
        await authService.RevokeAllForUserAsync(id, "admin_signout", ct);
        await audit.WriteAsync(AuditEvents.SessionsRevoked, currentUser.UserId, currentUser.Role, "User", id.ToString(), ct: ct);
    }

    /// <summary>Clears a sign-in lockout after too many failed attempts.</summary>
    public async Task UnlockAsync(Guid id, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var user = await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException();
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        await audit.WriteAsync(AuditEvents.UserUnlocked, currentUser.UserId, currentUser.Role, "User", id.ToString(), ct: ct);
    }

    private async Task<UserDto> GetUserAsync(Guid id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new UserDto(u.Id, u.FullName, u.Email!,
                (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == u.Id select r.Name).FirstOrDefault() ?? "",
                u.DepartmentId, u.Department != null ? u.Department.Name : null, u.IsActive, u.MustChangePassword,
                u.LockoutEnd != null && u.LockoutEnd > now, u.CreatedAt))
            .SingleAsync(ct);
    }

    private async Task ValidateDepartmentForRoleAsync(string role, int? departmentId, CancellationToken ct)
    {
        if (!Roles.RequiresDepartment(role)) return;
        if (departmentId is not { } d || !await db.Departments.AnyAsync(x => x.Id == d && x.IsActive, ct))
            throw ValidationException.For("departmentId", "Officers and field workers must belong to an active department.");
    }

    private async Task EnsureAnotherActiveAdminAsync(Guid excludingUserId, CancellationToken ct)
    {
        var admins = await userManager.GetUsersInRoleAsync(Roles.Administrator);
        if (!admins.Any(a => a.Id != excludingUserId && a.IsActive))
            throw new ConflictException("At least one active administrator must remain.", "last_admin");
    }

    private Task<bool> HasActiveAssignmentsAsync(Guid workerId, CancellationToken ct) =>
        db.Assignments.Where(a => a.WorkerId == workerId).AnyAsync(Projections.ActiveAssignment(), ct);

    // ---------------------------------------------------------------- master data

    public async Task<DepartmentDto> UpsertDepartmentAsync(int? id, UpsertDepartmentRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        new Validator().Required("code", r.Code, 20, 2).Required("name", r.Name, 100, 2).ThrowIfInvalid();
        var code = r.Code.Trim().ToUpperInvariant();
        if (await db.Departments.AnyAsync(d => d.Code == code && d.Id != (id ?? 0), ct))
            throw ValidationException.For("code", "Code already in use.");

        var entity = id is { } existing
            ? await db.Departments.SingleOrDefaultAsync(d => d.Id == existing, ct) ?? throw new NotFoundException()
            : db.Departments.Add(new Department { Code = code, Name = r.Name.Trim() }).Entity;
        entity.Code = code;
        entity.Name = r.Name.Trim();
        entity.IsActive = r.IsActive;
        await SaveMasterDataAsync(nameof(Department), entity, ct);
        return new DepartmentDto(entity.Id, entity.Code, entity.Name, entity.IsActive);
    }

    public async Task<WardDto> UpsertWardAsync(int? id, UpsertWardRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        new Validator().Required("code", r.Code, 20, 2).Required("name", r.Name, 100, 2)
            .Range("centroidLatitude", r.CentroidLatitude, -90, 90).Range("centroidLongitude", r.CentroidLongitude, -180, 180)
            .ThrowIfInvalid();
        var code = r.Code.Trim().ToUpperInvariant();
        if (await db.Wards.AnyAsync(w => w.Code == code && w.Id != (id ?? 0), ct))
            throw ValidationException.For("code", "Code already in use.");

        var entity = id is { } existing
            ? await db.Wards.SingleOrDefaultAsync(w => w.Id == existing, ct) ?? throw new NotFoundException()
            : db.Wards.Add(new Ward { Code = code, Name = r.Name.Trim() }).Entity;
        entity.Code = code;
        entity.Name = r.Name.Trim();
        entity.CentroidLatitude = r.CentroidLatitude;
        entity.CentroidLongitude = r.CentroidLongitude;
        entity.IsActive = r.IsActive;
        await SaveMasterDataAsync(nameof(Ward), entity, ct);
        return new WardDto(entity.Id, entity.Code, entity.Name, entity.CentroidLatitude, entity.CentroidLongitude, entity.IsActive);
    }

    public async Task<CategoryDto> UpsertCategoryAsync(int? id, UpsertCategoryRequest r, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        new Validator().Required("name", r.Name, 100, 2).Must(Enum.IsDefined(r.DefaultPriority), "defaultPriority", "Invalid priority.").ThrowIfInvalid();
        var dept = await db.Departments.SingleOrDefaultAsync(d => d.Id == r.DepartmentId, ct)
            ?? throw ValidationException.For("departmentId", "Select a valid department.");
        var name = r.Name.Trim();
        if (await db.Categories.AnyAsync(c => c.Name == name && c.Id != (id ?? 0), ct))
            throw ValidationException.For("name", "Name already in use.");

        var entity = id is { } existing
            ? await db.Categories.SingleOrDefaultAsync(c => c.Id == existing, ct) ?? throw new NotFoundException()
            : db.Categories.Add(new Category { Name = name }).Entity;
        entity.Name = name;
        entity.DepartmentId = dept.Id;
        entity.DefaultPriority = r.DefaultPriority;
        entity.IsActive = r.IsActive;
        await SaveMasterDataAsync(nameof(Category), entity, ct);
        return new CategoryDto(entity.Id, entity.Name, dept.Id, dept.Name, entity.DefaultPriority, entity.IsActive);
    }

    private async Task SaveMasterDataAsync(string type, object entity, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var id = entity switch { Department d => d.Id, Ward w => w.Id, Category c => c.Id, _ => 0 };
        await audit.WriteAsync(AuditEvents.MasterDataChanged, currentUser.UserId, currentUser.Role, type, id.ToString(), ct: ct);
    }

    // ---------------------------------------------------------------- resolution policies

    public async Task<IReadOnlyList<ResolutionPolicyDto>> GetPoliciesAsync(CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator, Roles.Officer);
        var stored = await db.ResolutionPolicies.AsNoTracking().ToListAsync(ct);
        return Enum.GetValues<Priority>()
            .Select(p => new ResolutionPolicyDto(p, stored.SingleOrDefault(s => s.Priority == p)?.ResolutionHours ?? Projections.DefaultResolutionHours(p)))
            .ToList();
    }

    public async Task<IReadOnlyList<ResolutionPolicyDto>> UpdatePoliciesAsync(IReadOnlyList<ResolutionPolicyDto> policies, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var v = new Validator();
        foreach (var p in policies)
        {
            v.Must(Enum.IsDefined(p.Priority), "priority", "Invalid priority.")
             .Must(p.ResolutionHours is >= 1 and <= 8760, $"{p.Priority}", "Resolution hours must be between 1 and 8760.");
        }
        v.Must(policies.Select(p => p.Priority).Distinct().Count() == policies.Count, "policies", "Each priority may appear only once.");
        v.ThrowIfInvalid();

        var stored = await db.ResolutionPolicies.ToListAsync(ct);
        foreach (var p in policies)
        {
            var entity = stored.SingleOrDefault(s => s.Priority == p.Priority);
            if (entity is null) db.ResolutionPolicies.Add(new ResolutionPolicy { Priority = p.Priority, ResolutionHours = p.ResolutionHours });
            else entity.ResolutionHours = p.ResolutionHours;
        }
        audit.Add(AuditEvents.PolicyChanged, nameof(ResolutionPolicy), null,
            policies.ToDictionary(p => p.Priority.ToString(), p => p.ResolutionHours));
        await db.SaveChangesAsync(ct);
        return await GetPoliciesAsync(ct);
    }

    // ---------------------------------------------------------------- tickets (de-identified references, BR-37)

    public async Task<AdminTicketDashboardDto> GetTicketDashboardAsync(CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var now = clock.GetUtcNow();
        var all = db.Complaints.AsNoTracking();
        var open = all.Where(c => c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected);

        var byStatus = await all.GroupBy(c => c.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var byDept = await db.Departments.AsNoTracking().OrderBy(d => d.Name)
            .Select(d => new DepartmentTicketStats(d.Id, d.Name,
                open.Count(c => c.DepartmentId == d.Id),
                open.Count(c => c.DepartmentId == d.Id && c.HandlingOfficerId == null),
                open.Count(c => c.DepartmentId == d.Id && c.DueAt != null && c.DueAt < now)))
            .ToListAsync(ct);

        var weekAgo = now.AddDays(-7);
        var officerRoleId = db.Roles.Where(r => r.Name == Roles.Officer).Select(r => r.Id);
        var load = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && db.UserRoles.Any(ur => ur.UserId == u.Id && officerRoleId.Contains(ur.RoleId)))
            .Select(u => new OfficerTicketLoad(u.Id, u.FullName, u.Department != null ? u.Department.Name : "",
                open.Count(c => c.HandlingOfficerId == u.Id),
                db.CitizenCalls.Count(x => x.OfficerId == u.Id && x.CalledAt >= weekAgo)))
            .ToListAsync(ct);

        return new AdminTicketDashboardDto(
            await all.CountAsync(ct),
            await open.CountAsync(ct),
            await open.CountAsync(c => c.HandlingOfficerId == null, ct),
            await open.CountAsync(c => c.DueAt != null && c.DueAt < now, ct),
            await all.CountAsync(c => c.Status == ComplaintStatus.Resolved && c.ResolvedAt >= now.AddDays(-30), ct),
            Enum.GetValues<ComplaintStatus>().Select(st => new CountItem(st.ToString(), byStatus.SingleOrDefault(x => x.Key == st)?.Count ?? 0)).ToList(),
            byDept,
            load.OrderBy(l => l.Department).ThenBy(l => l.Officer).ToList());
    }

    public async Task<PagedResult<AdminTicketDto>> GetTicketsAsync(AdminTicketQuery q, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var now = clock.GetUtcNow();
        var query = db.Complaints.AsNoTracking();
        if (q.Status is { } st) query = query.Where(c => c.Status == st);
        if (q.DepartmentId is { } dept) query = query.Where(c => c.DepartmentId == dept);
        if (q.WardId is { } ward) query = query.Where(c => c.WardId == ward);
        if (q.Unassigned == true) query = query.Where(c => c.HandlingOfficerId == null
            && c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected);
        if (q.Overdue == true) query = query.Where(Projections.Overdue(now));
        if (!string.IsNullOrWhiteSpace(q.Number)) query = query.Where(c => c.ComplaintNumber.Contains(q.Number.Trim()));

        // Projection deliberately excludes title, description, citizen, photos, location and call notes.
        return await query
            .OrderBy(c => c.Status == ComplaintStatus.Resolved || c.Status == ComplaintStatus.Rejected)
            .ThenBy(c => c.HandlingOfficerId != null)
            .ThenByDescending(c => c.CreatedAt)
            .Select(c => new AdminTicketDto(
                c.Id, c.ComplaintNumber, c.Category!.Name, c.Ward!.Name, c.DepartmentId, c.Department!.Name,
                c.Status, c.Priority, c.CreatedAt, c.DueAt,
                c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected && c.DueAt != null && c.DueAt < now,
                c.HandlingOfficerId, c.HandlingOfficer != null ? c.HandlingOfficer.FullName : null,
                c.Calls.Count(), c.Calls.Max(x => (DateTimeOffset?)x.CalledAt)))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }

    public async Task AssignHandlingOfficerAsync(Guid complaintId, AssignHandlingOfficerRequest r, CancellationToken ct)
    {
        var admin = currentUser.RequireRole(Roles.Administrator);
        var c = await db.Complaints.SingleOrDefaultAsync(x => x.Id == complaintId, ct) ?? throw new NotFoundException();
        var officerRoleId = db.Roles.Where(x => x.Name == Roles.Officer).Select(x => x.Id);
        var eligible = await db.Users.AnyAsync(u => u.Id == r.OfficerId && u.IsActive && u.DepartmentId == c.DepartmentId
            && db.UserRoles.Any(ur => ur.UserId == u.Id && officerRoleId.Contains(ur.RoleId)), ct);
        if (!eligible)
            throw ValidationException.For("officerId", "Select an active officer from the ticket's department.");

        Guards.Domain(() => c.AssignHandlingOfficer(admin, r.OfficerId, clock.GetUtcNow()));
        audit.Add(AuditEvents.HandlingOfficerAssigned, nameof(Complaint), complaintId.ToString(), new { officerId = r.OfficerId });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Unassigns an officer from their open tickets (deactivation, department or role change).</summary>
    private async Task ReleaseHandledTicketsAsync(Guid officerId, CancellationToken ct)
    {
        var tickets = await db.Complaints.Where(c => c.HandlingOfficerId == officerId
            && c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected).ToListAsync(ct);
        foreach (var t in tickets)
        {
            t.HandlingOfficerId = null;
            t.HandlingOfficerAssignedAt = null;
        }
        if (tickets.Count > 0) await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- audit viewer

    public async Task<PagedResult<AuditEventDto>> QueryAuditAsync(AuditQuery q, CancellationToken ct)
    {
        currentUser.RequireRole(Roles.Administrator);
        var query = db.AuditEvents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.EventType)) query = query.Where(e => e.EventType.StartsWith(q.EventType.Trim()));
        if (!string.IsNullOrWhiteSpace(q.EntityType)) query = query.Where(e => e.EntityType == q.EntityType);
        if (q.ActorId is { } actor) query = query.Where(e => e.ActorId == actor);
        if (q.From is { } from) query = query.Where(e => e.OccurredAt >= from);
        if (q.To is { } to) query = query.Where(e => e.OccurredAt <= to);

        return await query.OrderByDescending(e => e.Id)
            .Select(e => new AuditEventDto(e.Id, e.EventType, e.ActorId, e.ActorRole, e.EntityType, e.EntityId, e.Details, e.OccurredAt))
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }
}
