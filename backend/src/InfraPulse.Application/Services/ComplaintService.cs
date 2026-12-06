using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InfraPulse.Application.Services;

/// <summary>Citizen-facing complaint operations. Citizens only ever see their own complaints.</summary>
public sealed class ComplaintService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IComplaintNumberGenerator numbers,
    IAuditLog audit,
    TimeProvider clock,
    IOptions<ServiceAreaOptions> serviceArea)
{
    public async Task<CitizenComplaintDetailDto> CreateAsync(CreateComplaintRequest request, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen);
        var area = serviceArea.Value;

        new Validator()
            .Required("title", request.Title, 150, 5)
            .Required("description", request.Description, 2000, 10)
            .Optional("addressText", request.AddressText, 300)
            .Range("latitude", request.Latitude, area.MinLatitude, area.MaxLatitude)
            .Range("longitude", request.Longitude, area.MinLongitude, area.MaxLongitude)
            .ThrowIfInvalid();

        var category = await db.Categories.Include(c => c.Department)
            .SingleOrDefaultAsync(c => c.Id == request.CategoryId && c.IsActive && c.Department!.IsActive, ct)
            ?? throw ValidationException.For("categoryId", "Select a valid category.");
        if (!await db.Wards.AnyAsync(w => w.Id == request.WardId && w.IsActive, ct))
            throw ValidationException.For("wardId", "Select a valid ward.");

        var now = clock.GetUtcNow();
        var number = await numbers.NextAsync(now, ct);
        var complaint = Guards.Domain(() => Complaint.Create(number, request.Title, request.Description, category,
            request.WardId, request.Latitude, request.Longitude, request.AddressText, actor, now));

        db.Complaints.Add(complaint);
        audit.Add(AuditEvents.ComplaintCreated, nameof(Complaint), complaint.Id.ToString(), new { complaint.ComplaintNumber });
        await db.SaveChangesAsync(ct);
        return await GetMineAsync(complaint.Id, ct);
    }

    public async Task<PagedResult<ComplaintSummaryDto>> ListMineAsync(ComplaintStatus? status, int page, int pageSize, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen);
        var query = db.Complaints.AsNoTracking().Where(c => c.CitizenId == actor.Id);
        if (status is not null) query = query.Where(c => c.Status == status);
        return await query.OrderByDescending(c => c.CreatedAt)
            .SelectSummary(clock.GetUtcNow(), includeWorker: false)
            .ToPagedAsync(page, pageSize, ct);
    }

    public async Task<CitizenComplaintDetailDto> GetMineAsync(Guid id, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen);
        var c = await db.Complaints.AsNoTracking().AsSplitQuery()
            .Include(x => x.Category).Include(x => x.Ward).Include(x => x.Department)
            .Include(x => x.Photos).Include(x => x.History).Include(x => x.ReopenRequests).Include(x => x.Assignments)
            .Include(x => x.Calls)
            .SingleOrDefaultAsync(x => x.Id == id && x.CitizenId == actor.Id, ct)
            ?? throw new NotFoundException();

        var now = clock.GetUtcNow();
        var canReopen = c.Status == ComplaintStatus.Resolved
            && c.ResolvedAt is { } r && now - r <= Complaint.ReopenWindow
            && c.ReopenCount < Complaint.MaxCitizenReopens
            && c.ReopenRequests.All(x => x.Status != ReopenRequestStatus.Pending);

        // Citizens see their own report photos always; field evidence only once the work is resolved.
        var photos = c.Photos
            .Where(p => p.Kind == PhotoKind.Report || c.Status == ComplaintStatus.Resolved)
            .OrderBy(p => p.UploadedAt).Select(p => p.ToDto()).ToList();

        // History is shown by role only: staff identities are not disclosed to citizens (worker privacy).
        return new CitizenComplaintDetailDto(
            c.Id, c.ComplaintNumber, c.Title, c.Description, c.Category!.Name, c.Ward!.Name, c.Department!.Name,
            c.Latitude, c.Longitude, c.AddressText, c.Status, c.Priority, c.CreatedAt, c.DueAt, c.ResolvedAt,
            c.RejectionReason, c.ReopenCount, canReopen,
            CanUploadPhotos: c.Status == ComplaintStatus.Submitted,
            HasWorkerAssigned: c.Assignments.Any(a => a.IsActive),
            c.History.OrderBy(h => h.OccurredAt).Select(h => h.ToDto()).ToList(),
            photos,
            c.ReopenRequests.OrderByDescending(x => x.CreatedAt).Select(x => x.ToDto()).ToList(),
            OfficerCalls: c.Calls.OrderByDescending(x => x.CalledAt).Select(x => new CitizenCallDto(x.CalledAt, x.Outcome)).ToList());
    }

    public async Task<ReopenRequestDto> RequestReopenAsync(Guid id, ReopenRequestBody body, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen);
        new Validator().Required("reason", body.Reason, 1000, 10).ThrowIfInvalid();

        var complaint = await db.Complaints.Include(c => c.ReopenRequests)
            .SingleOrDefaultAsync(c => c.Id == id && c.CitizenId == actor.Id, ct)
            ?? throw new NotFoundException();

        var request = Guards.Domain(() => complaint.RequestReopen(actor, body.Reason, clock.GetUtcNow()));
        audit.Add(AuditEvents.ReopenRequested, nameof(Complaint), complaint.Id.ToString(), new { requestId = request.Id });
        await db.SaveChangesAsync(ct);
        return request.ToDto(complaint.ComplaintNumber);
    }
}
