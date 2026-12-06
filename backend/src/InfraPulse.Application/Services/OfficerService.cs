using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Application.Services;

/// <summary>
/// Municipal officer workflow. An officer may only see and act on complaints routed to their own department;
/// anything else is reported as "not found" so complaint existence is not disclosed across departments.
/// </summary>
public sealed class OfficerService(IAppDbContext db, ICurrentUser currentUser, IAuditLog audit, TimeProvider clock)
{
    // ---------------------------------------------------------------- queries

    public async Task<OfficerDashboardDto> GetDashboardAsync(CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        var now = clock.GetUtcNow();
        var since = now.AddDays(-30);
        var dept = db.Complaints.AsNoTracking().Where(c => c.DepartmentId == deptId);

        var counts = await dept.GroupBy(c => c.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int Count(ComplaintStatus s) => counts.SingleOrDefault(x => x.Key == s)?.Count ?? 0;

        return new OfficerDashboardDto(
            await db.Departments.Where(d => d.Id == deptId).Select(d => d.Name).SingleAsync(ct),
            Count(ComplaintStatus.Submitted), Count(ComplaintStatus.Verified), Count(ComplaintStatus.Assigned),
            Count(ComplaintStatus.InProgress), Count(ComplaintStatus.PendingReview), Count(ComplaintStatus.Reopened),
            await dept.CountAsync(Projections.Overdue(now), ct),
            await dept.CountAsync(c => c.Status == ComplaintStatus.Resolved && c.ResolvedAt >= since, ct),
            await db.ReopenRequests.CountAsync(r => r.Status == ReopenRequestStatus.Pending && r.Complaint!.DepartmentId == deptId, ct),
            await dept.CountAsync(c => c.HandlingOfficerId == actor.Id
                && c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected, ct));
    }

    public async Task<PagedResult<ComplaintSummaryDto>> GetQueueAsync(OfficerQueueQuery q, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        var now = clock.GetUtcNow();
        var query = db.Complaints.AsNoTracking().Where(c => c.DepartmentId == deptId);
        if (q.Mine == true) query = query.Where(c => c.HandlingOfficerId == actor.Id);

        if (q.Status is { } status) query = query.Where(c => c.Status == status);
        if (q.WardId is { } ward) query = query.Where(c => c.WardId == ward);
        if (q.CategoryId is { } cat) query = query.Where(c => c.CategoryId == cat);
        if (q.Priority is { } pr) query = query.Where(c => c.Priority == pr);
        if (q.Overdue == true) query = query.Where(Projections.Overdue(now));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            query = query.Where(c => c.ComplaintNumber.Contains(term) || c.Title.Contains(term));
        }

        // Most urgent first: open before closed, then priority, then oldest due date.
        return await query
            .OrderBy(c => c.Status == ComplaintStatus.Resolved || c.Status == ComplaintStatus.Rejected)
            .ThenByDescending(c => c.Priority)
            .ThenBy(c => c.DueAt ?? c.CreatedAt)
            .SelectSummary(now, includeWorker: true)
            .ToPagedAsync(q.Page, q.PageSize, ct);
    }

    public async Task<OfficerComplaintDetailDto> GetDetailAsync(Guid id, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        var c = await db.Complaints.AsNoTracking().AsSplitQuery()
            .Include(x => x.Category).Include(x => x.Ward).Include(x => x.Department).Include(x => x.Citizen)
            .Include(x => x.Photos).Include(x => x.History).Include(x => x.ReopenRequests)
            .Include(x => x.Assignments).ThenInclude(a => a.WorkLogs)
            .Include(x => x.Assignments).ThenInclude(a => a.Worker)
            .Include(x => x.HandlingOfficer)
            .Include(x => x.Calls).ThenInclude(call => call.Officer)
            .SingleOrDefaultAsync(x => x.Id == id && x.DepartmentId == deptId, ct)
            ?? throw new NotFoundException();

        var now = clock.GetUtcNow();
        var canLogCalls = c.HandlingOfficerId is null || c.HandlingOfficerId == actor.Id;
        return new OfficerComplaintDetailDto(
            c.Id, c.ComplaintNumber, c.Title, c.Description, c.CategoryId, c.Category!.Name, c.WardId, c.Ward!.Name,
            c.DepartmentId, c.Department!.Name, c.Latitude, c.Longitude, c.AddressText, c.Status, c.Priority,
            c.Citizen?.FullName ?? "Citizen", c.CreatedAt, c.VerifiedAt, c.DueAt, c.IsOverdue(now), c.ResolvedAt,
            c.RejectionReason, c.ReopenCount,
            c.Assignments.OrderByDescending(a => a.AssignedAt).Select(a => new AssignmentDto(
                a.Id, a.WorkerId, a.Worker?.FullName ?? "Field worker", a.Status, a.AssignedAt, a.RespondedAt,
                a.DeclineReason, a.StartedAt, a.SubmittedAt, a.SubmissionNote, a.ReviewedAt, a.ReviewNote,
                a.ReturnCount, a.OfficerNote, a.WorkLogs.OrderBy(w => w.CreatedAt).Select(w => w.ToDto()).ToList())).ToList(),
            c.Photos.OrderBy(p => p.UploadedAt).Select(p => p.ToDto()).ToList(),
            c.History.OrderBy(h => h.OccurredAt).Select(h => h.ToDto()).ToList(),
            c.ReopenRequests.OrderByDescending(r => r.CreatedAt).Select(r => r.ToDto(c.ComplaintNumber)).ToList(),
            Convert.ToBase64String(c.RowVersion),
            // The citizen's phone is disclosed only to officers who may call them about this ticket.
            canLogCalls ? c.Citizen?.PhoneNumber : null,
            c.HandlingOfficerId, c.HandlingOfficer?.FullName, canLogCalls,
            c.Calls.OrderByDescending(x => x.CalledAt)
                .Select(x => new CallLogDto(x.Id, x.Outcome, x.Notes, x.Officer?.FullName ?? "Officer", x.CalledAt)).ToList());
    }

    public async Task<IReadOnlyList<EligibleWorkerDto>> GetEligibleWorkersAsync(Guid complaintId, CancellationToken ct)
    {
        var (_, deptId) = await RequireOfficerAsync(ct);
        if (!await db.Complaints.AnyAsync(c => c.Id == complaintId && c.DepartmentId == deptId, ct))
            throw new NotFoundException();
        var workers = await EligibleWorkers(deptId)
            .Select(u => new EligibleWorkerDto(u.Id, u.FullName,
                db.Assignments.Count(a => a.WorkerId == u.Id && (a.Status == AssignmentStatus.Pending
                    || a.Status == AssignmentStatus.Accepted || a.Status == AssignmentStatus.InProgress
                    || a.Status == AssignmentStatus.Submitted))))
            .ToListAsync(ct);
        return workers.OrderBy(w => w.ActiveAssignments).ThenBy(w => w.FullName).ToList();
    }

    public async Task<IReadOnlyList<ReopenRequestDto>> GetReopenRequestsAsync(ReopenRequestStatus? status, CancellationToken ct)
    {
        var (_, deptId) = await RequireOfficerAsync(ct);
        var query = db.ReopenRequests.AsNoTracking().Where(r => r.Complaint!.DepartmentId == deptId);
        if (status is { } s) query = query.Where(r => r.Status == s);
        return await query.OrderByDescending(r => r.CreatedAt).Take(200)
            .Select(r => new ReopenRequestDto(r.Id, r.ComplaintId, r.Complaint!.ComplaintNumber, r.Reason, r.Status,
                r.CreatedAt, r.DecidedAt, r.DecisionNote))
            .ToListAsync(ct);
    }

    // ---------------------------------------------------------------- commands

    public async Task VerifyAsync(Guid id, VerifyRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        RequireDefined(r.Priority);
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        var hours = await db.ResolutionHoursAsync(r.Priority, ct);
        Guards.Domain(() => c.Verify(actor, r.Priority, hours, clock.GetUtcNow()));
        audit.Add(AuditEvents.ComplaintVerified, nameof(Complaint), id.ToString(), new { priority = r.Priority.ToString() });
        await db.SaveChangesAsync(ct);
    }

    public async Task RejectAsync(Guid id, RejectRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        new Validator().Required("reason", r.Reason, 500, 5).ThrowIfInvalid();
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        Guards.Domain(() => c.Reject(actor, r.Reason, clock.GetUtcNow()));
        audit.Add(AuditEvents.ComplaintRejected, nameof(Complaint), id.ToString());
        await db.SaveChangesAsync(ct);
    }

    public async Task ChangePriorityAsync(Guid id, ChangePriorityRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        RequireDefined(r.Priority);
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        var hours = await db.ResolutionHoursAsync(r.Priority, ct);
        Guards.Domain(() => c.ChangePriority(actor, r.Priority, hours, clock.GetUtcNow()));
        audit.Add(AuditEvents.PriorityChanged, nameof(Complaint), id.ToString(), new { priority = r.Priority.ToString() });
        await db.SaveChangesAsync(ct);
    }

    public async Task ChangeDepartmentAsync(Guid id, ChangeDepartmentRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        if (!await db.Departments.AnyAsync(d => d.Id == r.DepartmentId && d.IsActive, ct))
            throw ValidationException.For("departmentId", "Select a valid department.");
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        Guards.Domain(() => c.ChangeDepartment(actor, r.DepartmentId, clock.GetUtcNow()));
        audit.Add(AuditEvents.DepartmentChanged, nameof(Complaint), id.ToString(), new { from = deptId, to = r.DepartmentId });
        await db.SaveChangesAsync(ct);
    }

    public async Task AssignAsync(Guid id, AssignRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        new Validator().Optional("note", r.Note, 500).ThrowIfInvalid();
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        if (!await EligibleWorkers(deptId).AnyAsync(u => u.Id == r.WorkerId, ct))
            throw ValidationException.For("workerId", "The selected worker is not an active field worker in this department.");

        var assignment = Guards.Domain(() => c.Assign(r.WorkerId, actor, r.Note, clock.GetUtcNow()));
        db.Assignments.Add(assignment);
        audit.Add(AuditEvents.ComplaintAssigned, nameof(Complaint), id.ToString(), new { assignmentId = assignment.Id, workerId = r.WorkerId });
        await db.SaveChangesAsync(ct);
    }

    public async Task ReviewAsync(Guid id, ReviewRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        new Validator().Optional("note", r.Note, 1000).ThrowIfInvalid();
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        Guards.Domain(() => c.ReviewCompletion(actor, r.Approve, r.Note, clock.GetUtcNow()));
        audit.Add(r.Approve ? AuditEvents.CompletionApproved : AuditEvents.CompletionReturned, nameof(Complaint), id.ToString());
        await db.SaveChangesAsync(ct);
    }

    public async Task ReopenAsync(Guid id, OfficerReopenRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        new Validator().Required("reason", r.Reason, 500, 5).ThrowIfInvalid();
        var c = await LoadAsync(id, deptId, r.RowVersion, ct);
        var hours = await db.ResolutionHoursAsync(c.Priority ?? Priority.Medium, ct);
        Guards.Domain(() => c.Reopen(actor, r.Reason, hours, clock.GetUtcNow()));
        audit.Add(AuditEvents.ComplaintReopened, nameof(Complaint), id.ToString(), new { initiatedBy = "officer" });
        await db.SaveChangesAsync(ct);
    }

    public async Task DecideReopenRequestAsync(Guid requestId, DecideReopenRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        new Validator().Optional("note", r.Note, 500).ThrowIfInvalid();
        var complaintId = await db.ReopenRequests.Where(x => x.Id == requestId && x.Complaint!.DepartmentId == deptId)
            .Select(x => (Guid?)x.ComplaintId).SingleOrDefaultAsync(ct) ?? throw new NotFoundException();
        var c = await LoadAsync(complaintId, deptId, null, ct);
        var hours = await db.ResolutionHoursAsync(c.Priority ?? Priority.Medium, ct);
        Guards.Domain(() => c.DecideReopenRequest(requestId, actor, r.Approve, r.Note, hours, clock.GetUtcNow()));
        audit.Add(AuditEvents.ReopenDecided, nameof(Complaint), complaintId.ToString(), new { requestId, approved = r.Approve });
        if (r.Approve) audit.Add(AuditEvents.ComplaintReopened, nameof(Complaint), complaintId.ToString(), new { initiatedBy = "citizen_request" });
        await db.SaveChangesAsync(ct);
    }

    public async Task<CallLogDto> LogCallAsync(Guid id, LogCallRequest r, CancellationToken ct)
    {
        var (actor, deptId) = await RequireOfficerAsync(ct);
        if (!Enum.IsDefined(r.Outcome)) throw ValidationException.For("outcome", "Select a call outcome.");
        new Validator().Optional("notes", r.Notes, 1000).ThrowIfInvalid();
        var c = await db.Complaints.SingleOrDefaultAsync(x => x.Id == id && x.DepartmentId == deptId, ct)
            ?? throw new NotFoundException();
        var call = Guards.Domain(() => c.LogCitizenCall(actor, r.Outcome, r.Notes, clock.GetUtcNow()));
        db.CitizenCalls.Add(call);
        // Identifiers and outcome only; call notes stay in the department's record, not in the audit trail.
        audit.Add(AuditEvents.CitizenCalled, nameof(Complaint), id.ToString(), new { callId = call.Id, outcome = r.Outcome.ToString() });
        await db.SaveChangesAsync(ct);
        var name = await db.Users.Where(u => u.Id == actor.Id).Select(u => u.FullName).SingleAsync(ct);
        return new CallLogDto(call.Id, call.Outcome, call.Notes, name, call.CalledAt);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<(Actor Actor, int DepartmentId)> RequireOfficerAsync(CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Officer);
        var dept = await db.Users.Where(u => u.Id == actor.Id && u.IsActive).Select(u => u.DepartmentId).SingleOrDefaultAsync(ct);
        return dept is { } d ? (actor, d) : throw new ForbiddenException("Your account is not assigned to a department.");
    }

    private IQueryable<ApplicationUser> EligibleWorkers(int deptId)
    {
        var workerRoleId = db.Roles.Where(r => r.Name == Roles.FieldWorker).Select(r => r.Id);
        return db.Users.Where(u => u.IsActive && u.DepartmentId == deptId
            && db.UserRoles.Any(ur => ur.UserId == u.Id && workerRoleId.Contains(ur.RoleId)));
    }

    private async Task<Complaint> LoadAsync(Guid id, int deptId, string? rowVersion, CancellationToken ct)
    {
        var c = await db.Complaints.AsSplitQuery()
            .Include(x => x.Assignments).Include(x => x.ReopenRequests).Include(x => x.Photos)
            .SingleOrDefaultAsync(x => x.Id == id && x.DepartmentId == deptId, ct)
            ?? throw new NotFoundException();
        db.SetOriginalRowVersion(c, rowVersion);
        return c;
    }

    private static void RequireDefined(Priority p)
    {
        if (!Enum.IsDefined(p)) throw ValidationException.For("priority", "Invalid priority.");
    }
}
