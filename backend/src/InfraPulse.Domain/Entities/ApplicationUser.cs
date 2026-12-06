using Microsoft.AspNetCore.Identity;

namespace InfraPulse.Domain.Entities;

public class ApplicationUser : IdentityUser<Guid>
{
    public required string FullName { get; set; }

    /// <summary>Department for Officers and Field Workers; null for Citizens and Administrators.</summary>
    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Set for bootstrap / admin-reset accounts: the user must change their password before any other action.</summary>
    public bool MustChangePassword { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>SHA-256 hash of the opaque token; the raw value is never stored.</summary>
    public required string TokenHash { get; set; }

    /// <summary>All tokens produced by rotation from one login share a family; reuse of a rotated token revokes the family.</summary>
    public Guid FamilyId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }
    public string? ReplacedByHash { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

/// <summary>
/// Single-use, short-lived ticket that lets a signed-in officer or administrator open the Operations Portal without
/// typing their password again (single sign-on from the web app). Only the SHA-256 hash is stored.
/// </summary>
public class PortalTicket
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}
