using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InfraPulse.Application.Services;

/// <summary>Upload and retrieval of complaint photos with object-level access control.</summary>
public sealed class PhotoService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IImageProcessor imageProcessor,
    IFileStorage storage,
    IAuditLog audit,
    TimeProvider clock,
    IOptions<UploadOptions> uploadOptions)
{
    /// <summary>Citizen adds a report photo to their own complaint while it is still awaiting verification.</summary>
    public async Task<PhotoDto> UploadReportPhotoAsync(Guid complaintId, Stream content, long length, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen);
        var complaint = await db.Complaints.Include(c => c.Photos)
            .SingleOrDefaultAsync(c => c.Id == complaintId && c.CitizenId == actor.Id, ct)
            ?? throw new NotFoundException();
        if (complaint.Status != ComplaintStatus.Submitted)
            throw new ConflictException("Photos can only be added before the complaint is verified.", "invalid_state");

        return await StoreAsync(complaint, null, PhotoKind.Report, actor, content, length, ct);
    }

    /// <summary>Field worker adds before/after evidence to their own active assignment.</summary>
    public async Task<PhotoDto> UploadWorkPhotoAsync(Guid assignmentId, PhotoKind kind, Stream content, long length, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.FieldWorker);
        if (kind is not (PhotoKind.Before or PhotoKind.After))
            throw ValidationException.For("kind", "Kind must be Before or After.");

        var complaint = await db.Complaints.Include(c => c.Photos).Include(c => c.Assignments)
            .SingleOrDefaultAsync(c => c.Assignments.Any(a => a.Id == assignmentId && a.WorkerId == actor.Id), ct)
            ?? throw new NotFoundException();
        Guards.Domain(() => complaint.EnsureCanUploadEvidence(assignmentId, actor));

        return await StoreAsync(complaint, assignmentId, kind, actor, content, length, ct);
    }

    private async Task<PhotoDto> StoreAsync(Complaint complaint, Guid? assignmentId, PhotoKind kind, Actor actor, Stream content, long length, CancellationToken ct)
    {
        var limit = uploadOptions.Value.MaxPhotosPerKind;
        if (complaint.Photos.Count(p => p.Kind == kind && p.AssignmentId == assignmentId) >= limit)
            throw new ConflictException($"At most {limit} {kind.ToString().ToLowerInvariant()} photos are allowed.", "photo_limit");

        var processed = await imageProcessor.ProcessAsync(content, length, ct);
        var id = Guid.CreateVersion7();
        var key = $"complaints/{complaint.Id:N}/{id:N}.jpg";
        await storage.SaveAsync(key, processed.Content, ct);

        var photo = new ComplaintPhoto
        {
            Id = id,
            ComplaintId = complaint.Id,
            AssignmentId = assignmentId,
            Kind = kind,
            StorageKey = key,
            ContentType = processed.ContentType,
            Width = processed.Width,
            Height = processed.Height,
            SizeBytes = processed.Content.LongLength,
            UploadedById = actor.Id,
            UploadedAt = clock.GetUtcNow(),
        };
        db.ComplaintPhotos.Add(photo);
        audit.Add(AuditEvents.PhotoUploaded, nameof(Complaint), complaint.Id.ToString(), new { photoId = id, kind = kind.ToString() });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(key, CancellationToken.None);
            throw;
        }
        return photo.ToDto();
    }

    /// <summary>Opens a photo for viewing if, and only if, the caller may see it.</summary>
    public async Task<(Stream Content, string ContentType)> OpenAsync(Guid photoId, CancellationToken ct)
    {
        var actor = currentUser.RequireRole(Roles.Citizen, Roles.Officer, Roles.FieldWorker);
        var photo = await db.ComplaintPhotos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == photoId, ct)
            ?? throw new NotFoundException();
        var complaint = await db.Complaints.AsNoTracking()
            .Where(c => c.Id == photo.ComplaintId)
            .Select(c => new { c.CitizenId, c.DepartmentId, c.Status })
            .SingleAsync(ct);

        var allowed = actor.Role switch
        {
            Roles.Citizen => complaint.CitizenId == actor.Id
                && (photo.Kind == PhotoKind.Report || complaint.Status == ComplaintStatus.Resolved),
            Roles.Officer => await db.Users.AnyAsync(u => u.Id == actor.Id && u.IsActive && u.DepartmentId == complaint.DepartmentId, ct),
            Roles.FieldWorker => await db.Assignments.AnyAsync(a =>
                a.ComplaintId == photo.ComplaintId && a.WorkerId == actor.Id
                && a.Status != AssignmentStatus.Cancelled && a.Status != AssignmentStatus.Declined
                && (photo.Kind == PhotoKind.Report || photo.AssignmentId == a.Id), ct),
            _ => false,
        };
        if (!allowed) throw new NotFoundException();

        var stream = await storage.OpenReadAsync(photo.StorageKey, ct) ?? throw new NotFoundException();
        return (stream, photo.ContentType);
    }
}
