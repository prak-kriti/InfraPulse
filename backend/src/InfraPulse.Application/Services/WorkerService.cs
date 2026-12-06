using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Application.Services;

/// <summary>
/// Field-worker operations. Access is assignment-scoped: a worker sees only complaints they are (or were, to
/// completion) assigned to, and never the reporting citizen's identity or contact details.
/// </summary>
public sealed class WorkerService(IAppDbContext db, ICurrentUser currentUser, IAuditLog audit, TimeProvider clock)
{
    public async Task<IReadOnlyList<WorkerAssignmentSummaryDto>> ListAsync(bool activeOnly, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.FieldWorker);
        var now = clock.GetUtcNow();
        var query = db.Assignments.AsNoTracking().Where(a => a.WorkerId == actor.Id);
        query = activeOnly
            ? query.Where(Projections.ActiveAssignment())
            : query.Where(a => a.Status != AssignmentStatus.Cancelled && a.Status != AssignmentStatus.Declined);

        return await query
            .OrderBy(a => a.Status == AssignmentStatus.Completed)
            .ThenByDescending(a => a.Complaint!.Priority)
            .ThenBy(a => a.Complaint!.DueAt)
            .Take(200)
            .Select(a => new WorkerAssignmentSummaryDto(
                a.Id, a.ComplaintId, a.Complaint!.ComplaintNumber, a.Complaint.Title, a.Complaint.Category!.Name,
                a.Complaint.Ward!.Name, a.Complaint.Priority, a.Status, a.Complaint.Status, a.AssignedAt, a.Complaint.DueAt,
                a.Complaint.Status != ComplaintStatus.Resolved && a.Complaint.Status != ComplaintStatus.Rejected
                    && a.Complaint.DueAt != null && a.Complaint.DueAt < now))
            .ToListAsync(ct);
    }

    public async Task<WorkerAssignmentDetailDto> GetAsync(Guid assignmentId, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.FieldWorker);
        var a = await db.Assignments.AsNoTracking().AsSplitQuery()
            .Include(x => x.WorkLogs)
            .Include(x => x.Complaint).ThenInclude(c => c!.Category)
            .Include(x => x.Complaint).ThenInclude(c => c!.Ward)
            .Include(x => x.Complaint).ThenInclude(c => c!.Photos)
            .SingleOrDefaultAsync(x => x.Id == assignmentId && x.WorkerId == actor.Id
                && x.Status != AssignmentStatus.Cancelled && x.Status != AssignmentStatus.Declined, ct)
            ?? throw new NotFoundException();

        var c = a.Complaint!;
        var photos = c.Photos.Where(p => p.Kind == PhotoKind.Report || p.AssignmentId == a.Id)
            .OrderBy(p => p.UploadedAt).Select(p => p.ToDto()).ToList();

        return new WorkerAssignmentDetailDto(
            a.Id, c.Id, c.ComplaintNumber, c.Title, c.Description, c.Category!.Name, c.Ward!.Name,
            c.Latitude, c.Longitude, c.AddressText, c.Priority, a.Status, c.Status, a.AssignedAt, c.DueAt,
            c.IsOverdue(clock.GetUtcNow()), a.OfficerNote, a.ReviewNote, a.ReturnCount, photos,
            a.WorkLogs.OrderBy(w => w.CreatedAt).Select(w => w.ToDto()).ToList());
    }

    public Task AcceptAsync(Guid assignmentId, CancellationToken ct) =>
        ExecuteAsync(assignmentId, AuditEvents.AssignmentAccepted, (c, actor, now) => c.AcceptAssignment(assignmentId, actor, now), ct);

    public Task DeclineAsync(Guid assignmentId, DeclineRequest r, CancellationToken ct)
    {
        new Validator().Required("reason", r.Reason, 500, 5).ThrowIfInvalid();
        return ExecuteAsync(assignmentId, AuditEvents.AssignmentDeclined, (c, actor, now) => c.DeclineAssignment(assignmentId, actor, r.Reason, now), ct);
    }

    public Task StartAsync(Guid assignmentId, CancellationToken ct) =>
        ExecuteAsync(assignmentId, AuditEvents.WorkStarted, (c, actor, now) => c.StartWork(assignmentId, actor, now), ct);

    public Task SubmitAsync(Guid assignmentId, SubmitWorkRequest r, CancellationToken ct)
    {
        new Validator().Optional("note", r.Note, 1000).ThrowIfInvalid();
        return ExecuteAsync(assignmentId, AuditEvents.WorkSubmitted, (c, actor, now) => c.SubmitForReview(assignmentId, actor, r.Note, now), ct);
    }

    public async Task<WorkLogDto> AddWorkLogAsync(Guid assignmentId, WorkLogRequest r, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.FieldWorker);
        new Validator().Required("note", r.Note, 1000, 2).ThrowIfInvalid();
        var c = await LoadAsync(assignmentId, actor, ct);
        Guards.Domain(() => c.EnsureCanAddWorkLog(assignmentId, actor));

        var log = new WorkLog
        {
            Id = Guid.CreateVersion7(),
            AssignmentId = assignmentId,
            AuthorId = actor.Id,
            Note = r.Note.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };
        db.WorkLogs.Add(log);
        audit.Add(AuditEvents.WorkLogged, nameof(Assignment), assignmentId.ToString());
        await db.SaveChangesAsync(ct);
        return log.ToDto();
    }

    private async Task ExecuteAsync(Guid assignmentId, string auditEvent, Action<Complaint, Actor, DateTimeOffset> action, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.FieldWorker);
        var c = await LoadAsync(assignmentId, actor, ct);
        Guards.Domain(() => action(c, actor, clock.GetUtcNow()));
        audit.Add(auditEvent, nameof(Assignment), assignmentId.ToString(), new { complaintId = c.Id });
        await db.SaveChangesAsync(ct);
    }

    private async Task<Complaint> LoadAsync(Guid assignmentId, Actor actor, CancellationToken ct) =>
        await db.Complaints.AsSplitQuery().Include(c => c.Assignments).Include(c => c.Photos)
            .SingleOrDefaultAsync(c => c.Assignments.Any(a => a.Id == assignmentId && a.WorkerId == actor.Id
                && a.Status != AssignmentStatus.Cancelled && a.Status != AssignmentStatus.Declined), ct)
        ?? throw new NotFoundException();
}
