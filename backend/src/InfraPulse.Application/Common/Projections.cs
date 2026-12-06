using System.Linq.Expressions;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Application.Common;

internal static class Projections
{
    public static string PhotoUrl(Guid id) => $"/api/photos/{id}";

    public static PhotoDto ToDto(this ComplaintPhoto p) => new(p.Id, p.Kind, p.Width, p.Height, p.UploadedAt, PhotoUrl(p.Id));

    public static HistoryDto ToDto(this ComplaintHistory h) => new(h.FromStatus, h.ToStatus, h.ActorRole, h.Note, h.OccurredAt);

    public static ReopenRequestDto ToDto(this ReopenRequest r, string? complaintNumber = null) =>
        new(r.Id, r.ComplaintId, complaintNumber, r.Reason, r.Status, r.CreatedAt, r.DecidedAt, r.DecisionNote);

    public static WorkLogDto ToDto(this WorkLog w) => new(w.Id, w.Note, w.CreatedAt);

    /// <summary>SQL-translatable "is overdue" predicate.</summary>
    public static Expression<Func<Complaint, bool>> Overdue(DateTimeOffset now) =>
        c => c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected && c.DueAt != null && c.DueAt < now;

    public static Expression<Func<Complaint, bool>> Open() =>
        c => c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected;

    public static Expression<Func<Assignment, bool>> ActiveAssignment() =>
        a => a.Status == AssignmentStatus.Pending || a.Status == AssignmentStatus.Accepted
          || a.Status == AssignmentStatus.InProgress || a.Status == AssignmentStatus.Submitted;

    public static IQueryable<ComplaintSummaryDto> SelectSummary(this IQueryable<Complaint> query, DateTimeOffset now, bool includeWorker) =>
        query.Select(c => new ComplaintSummaryDto(
            c.Id, c.ComplaintNumber, c.Title, c.Category!.Name, c.Ward!.Name, c.Department!.Name,
            c.Status, c.Priority, c.CreatedAt, c.UpdatedAt, c.DueAt,
            c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected && c.DueAt != null && c.DueAt < now,
            includeWorker
                ? c.Assignments
                    .Where(a => a.Status == AssignmentStatus.Pending || a.Status == AssignmentStatus.Accepted
                             || a.Status == AssignmentStatus.InProgress || a.Status == AssignmentStatus.Submitted)
                    .Select(a => a.Worker!.FullName).FirstOrDefault()
                : null,
            includeWorker && c.HandlingOfficer != null ? c.HandlingOfficer.FullName : null));

    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<T>(items, page, pageSize, total);
    }

    /// <summary>Default SLA used if an administrator has not configured a policy for a priority.</summary>
    public static int DefaultResolutionHours(Priority p) => p switch
    {
        Priority.Critical => 24,
        Priority.High => 72,
        Priority.Medium => 168,
        _ => 336,
    };

    public static async Task<int> ResolutionHoursAsync(this IAppDbContext db, Priority priority, CancellationToken ct)
    {
        var hours = await db.ResolutionPolicies.Where(p => p.Priority == priority).Select(p => (int?)p.ResolutionHours).SingleOrDefaultAsync(ct);
        return hours ?? DefaultResolutionHours(priority);
    }
}

internal static class Guards
{
    public static Actor RequireRole(this ICurrentUser user, params string[] roles)
    {
        if (!user.IsAuthenticated) throw new UnauthorizedException();
        if (!roles.Contains(user.Role)) throw new ForbiddenException();
        return new Actor(user.UserId, user.Role);
    }

    /// <summary>Wraps a domain rule violation as a 409 conflict for the hosts.</summary>
    public static T Domain<T>(Func<T> action)
    {
        try { return action(); }
        catch (DomainException ex) when (ex.Code == "not_found") { throw new NotFoundException(ex.Message); }
        catch (DomainException ex) { throw new ConflictException(ex.Message, ex.Code); }
    }

    public static void Domain(Action action) => Domain(() => { action(); return 0; });
}
