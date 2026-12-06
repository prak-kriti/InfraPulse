using InfraPulse.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace InfraPulse.Application.Common;

/// <summary>Persistence port. Implemented by the EF Core DbContext in Infrastructure.</summary>
public interface IAppDbContext
{
    DbSet<ApplicationUser> Users { get; }
    DbSet<IdentityRole<Guid>> Roles { get; }
    DbSet<IdentityUserRole<Guid>> UserRoles { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<PortalTicket> PortalTickets { get; }
    DbSet<Department> Departments { get; }
    DbSet<Ward> Wards { get; }
    DbSet<Category> Categories { get; }
    DbSet<ResolutionPolicy> ResolutionPolicies { get; }
    DbSet<Complaint> Complaints { get; }
    DbSet<Assignment> Assignments { get; }
    DbSet<WorkLog> WorkLogs { get; }
    DbSet<ComplaintPhoto> ComplaintPhotos { get; }
    DbSet<ComplaintHistory> ComplaintHistory { get; }
    DbSet<ReopenRequest> ReopenRequests { get; }
    DbSet<CitizenCall> CitizenCalls { get; }
    DbSet<AuditEvent> AuditEvents { get; }

    DatabaseFacade Database { get; }

    /// <summary>Saves changes. Concurrency and unique-constraint violations surface as <see cref="ConflictException"/>.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies a client-supplied rowversion so a stale update fails with a conflict.</summary>
    void SetOriginalRowVersion(Complaint complaint, string? rowVersionBase64);
}

/// <summary>The authenticated caller, resolved from JWT (API) or cookie (Portal) claims.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid UserId { get; }
    string Role { get; }
    string? IpAddress { get; }
}

public interface IComplaintNumberGenerator
{
    Task<string> NextAsync(DateTimeOffset now, CancellationToken ct);
}

public sealed record ProcessedImage(byte[] Content, string ContentType, int Width, int Height);

public interface IImageProcessor
{
    /// <summary>Validates, bounds, strips all metadata (EXIF/GPS/XMP/IPTC) and re-encodes an uploaded image.</summary>
    Task<ProcessedImage> ProcessAsync(Stream input, long declaredLength, CancellationToken ct);

    /// <summary>Generates a synthetic placeholder image (used by fixture packs; no real photos in the capstone).</summary>
    Task<ProcessedImage> CreatePlaceholderAsync(string label, int seed, CancellationToken ct);
}

public interface IFileStorage
{
    Task SaveAsync(string key, byte[] content, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

public sealed record AccessTokenResult(string Token, DateTimeOffset ExpiresAt);

public interface ITokenService
{
    AccessTokenResult CreateAccessToken(ApplicationUser user, string role);
    string CreateRefreshTokenValue();
    string Hash(string refreshToken);
    TimeSpan RefreshTokenLifetime { get; }
}

/// <summary>Outbound notifications. v1 uses a development sender that only logs (no real email is sent).</summary>
public interface INotificationSender
{
    Task SendPasswordResetAsync(string email, string resetToken, CancellationToken ct);
}
