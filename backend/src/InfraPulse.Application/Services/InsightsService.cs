using System.Globalization;
using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InfraPulse.Application.Services;

/// <summary>
/// Map markers and analytics with role-specific data restrictions:
/// <list type="bullet">
/// <item>Officer — own department, precise locations, worker workload.</item>
/// <item>Field worker — own non-cancelled assignments only (map).</item>
/// <item>Citizen — own complaints precisely; other verified public issues with coarsened coordinates and no identifiers/text.</item>
/// <item>Administrator — de-identified city-wide aggregates only; no map, no names, no complaint content (BR-37).</item>
/// </list>
/// </summary>
public sealed class InsightsService(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock, IOptions<ServiceAreaOptions> area)
{
    private const int MaxMarkers = 1500;

    public async Task<IReadOnlyList<MapMarkerDto>> GetMapAsync(ComplaintStatus? status, int? categoryId, int? wardId, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen, Roles.Officer, Roles.FieldWorker);
        var now = clock.GetUtcNow();
        var query = db.Complaints.AsNoTracking();
        if (status is { } s) query = query.Where(c => c.Status == s);
        if (categoryId is { } cat) query = query.Where(c => c.CategoryId == cat);
        if (wardId is { } w) query = query.Where(c => c.WardId == w);

        switch (actor.Role)
        {
            case Roles.Officer:
            {
                var dept = await db.Users.Where(u => u.Id == actor.Id && u.IsActive).Select(u => u.DepartmentId).SingleOrDefaultAsync(ct)
                    ?? throw new ForbiddenException("Your account is not assigned to a department.");
                return await Precise(query.Where(c => c.DepartmentId == dept), now).ToListAsync(ct);
            }
            case Roles.FieldWorker:
                return await Precise(query.Where(c => c.Assignments.Any(a => a.WorkerId == actor.Id
                    && a.Status != AssignmentStatus.Cancelled && a.Status != AssignmentStatus.Declined)), now).ToListAsync(ct);

            default: // Citizen
            {
                var own = await Precise(query.Where(c => c.CitizenId == actor.Id), now).ToListAsync(ct);
                var recent = now.AddDays(-30);
                var digits = area.Value.PublicMapPrecision;
                var publicRows = await query
                    .Where(c => c.CitizenId != actor.Id
                        && c.Status != ComplaintStatus.Submitted && c.Status != ComplaintStatus.Rejected
                        && (c.Status != ComplaintStatus.Resolved || c.ResolvedAt >= recent))
                    .OrderByDescending(c => c.UpdatedAt).Take(MaxMarkers)
                    .Select(c => new { c.Latitude, c.Longitude, c.Status, Category = c.Category!.Name, c.Priority })
                    .ToListAsync(ct);
                var coarse = publicRows.Select(c => new MapMarkerDto(
                    null, null, null, Math.Round(c.Latitude, digits), Math.Round(c.Longitude, digits),
                    c.Status, c.Category, c.Priority, false, false));
                return [.. own, .. coarse];
            }
        }
    }

    private static IQueryable<MapMarkerDto> Precise(IQueryable<Complaint> q, DateTimeOffset now) =>
        q.OrderByDescending(c => c.UpdatedAt).Take(MaxMarkers).Select(c => new MapMarkerDto(
            c.Id, c.ComplaintNumber, c.Title, c.Latitude, c.Longitude, c.Status, c.Category!.Name, c.Priority,
            c.Status != ComplaintStatus.Resolved && c.Status != ComplaintStatus.Rejected && c.DueAt != null && c.DueAt < now,
            true));

    public async Task<AnalyticsDto> GetAnalyticsAsync(CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Officer, Roles.Administrator);
        var now = clock.GetUtcNow();
        var query = db.Complaints.AsNoTracking();
        string scope;
        int? deptId = null;

        if (actor.Role == Roles.Officer)
        {
            deptId = await db.Users.Where(u => u.Id == actor.Id && u.IsActive).Select(u => u.DepartmentId).SingleOrDefaultAsync(ct)
                ?? throw new ForbiddenException("Your account is not assigned to a department.");
            query = query.Where(c => c.DepartmentId == deptId);
            scope = await db.Departments.Where(d => d.Id == deptId).Select(d => d.Name).SingleAsync(ct);
        }
        else
        {
            scope = "All departments (de-identified aggregates)";
        }

        var byStatus = await query.GroupBy(c => c.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var byWard = await query.GroupBy(c => c.Ward!.Name).Select(g => new CountItem(g.Key, g.Count())).ToListAsync(ct);
        var byCategory = await query.GroupBy(c => c.Category!.Name).Select(g => new CountItem(g.Key, g.Count())).ToListAsync(ct);
        var byPriority = await query.Where(c => c.Priority != null).GroupBy(c => c.Priority!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var overdue = await query.CountAsync(Projections.Overdue(now), ct);

        var sixMonthsAgo = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(-5);
        var created = await query.Where(c => c.CreatedAt >= sixMonthsAgo).Select(c => c.CreatedAt).ToListAsync(ct);
        var resolved = await query.Where(c => c.ResolvedAt != null && c.ResolvedAt >= sixMonthsAgo)
            .Select(c => new { c.CreatedAt, ResolvedAt = c.ResolvedAt!.Value }).ToListAsync(ct);

        var monthly = Enumerable.Range(0, 6).Select(i =>
        {
            var start = sixMonthsAgo.AddMonths(i);
            var end = start.AddMonths(1);
            return new TrendPoint(start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                created.Count(d => d >= start && d < end),
                resolved.Count(r => r.ResolvedAt >= start && r.ResolvedAt < end));
        }).ToList();

        double? avgHours = resolved.Count == 0 ? null
            : Math.Round(resolved.Average(r => (r.ResolvedAt - r.CreatedAt).TotalHours), 1);

        IReadOnlyList<WorkloadItem>? workload = null;
        if (deptId is { } d)
        {
            var since = now.AddDays(-30);
            var workerRoleId = db.Roles.Where(r => r.Name == Roles.FieldWorker).Select(r => r.Id);
            workload = await db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.DepartmentId == d && db.UserRoles.Any(ur => ur.UserId == u.Id && workerRoleId.Contains(ur.RoleId)))
                .Select(u => new WorkloadItem(u.FullName,
                    db.Assignments.Count(a => a.WorkerId == u.Id && (a.Status == AssignmentStatus.Pending || a.Status == AssignmentStatus.Accepted
                        || a.Status == AssignmentStatus.InProgress || a.Status == AssignmentStatus.Submitted)),
                    db.Assignments.Count(a => a.WorkerId == u.Id && a.Status == AssignmentStatus.Completed && a.ReviewedAt >= since)))
                .ToListAsync(ct);
            workload = workload.OrderByDescending(w => w.Active).ThenBy(w => w.Worker).ToList();
        }

        var total = byStatus.Sum(x => x.Count);
        var closed = byStatus.Where(x => x.Key is ComplaintStatus.Resolved or ComplaintStatus.Rejected).Sum(x => x.Count);

        return new AnalyticsDto(
            scope, total, total - closed, overdue, avgHours,
            Enum.GetValues<ComplaintStatus>().Select(s => new CountItem(s.ToString(), byStatus.SingleOrDefault(x => x.Key == s)?.Count ?? 0)).ToList(),
            byWard.OrderByDescending(x => x.Count).ToList(),
            byCategory.OrderByDescending(x => x.Count).ToList(),
            Enum.GetValues<Priority>().Select(p => new CountItem(p.ToString(), byPriority.SingleOrDefault(x => x.Key == p)?.Count ?? 0)).ToList(),
            monthly, workload);
    }
}
