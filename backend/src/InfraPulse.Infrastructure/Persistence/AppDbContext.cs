using InfraPulse.Application.Common;
using InfraPulse.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IAppDbContext
{
    public const string ComplaintNumberSequence = "ComplaintNumbers";

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PortalTicket> PortalTickets => Set<PortalTicket>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Ward> Wards => Set<Ward>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ResolutionPolicy> ResolutionPolicies => Set<ResolutionPolicy>();
    public DbSet<Complaint> Complaints => Set<Complaint>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<WorkLog> WorkLogs => Set<WorkLog>();
    public DbSet<ComplaintPhoto> ComplaintPhotos => Set<ComplaintPhoto>();
    public DbSet<ComplaintHistory> ComplaintHistory => Set<ComplaintHistory>();
    public DbSet<ReopenRequest> ReopenRequests => Set<ReopenRequest>();
    public DbSet<CitizenCall> CitizenCalls => Set<CitizenCall>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public void SetOriginalRowVersion(Complaint complaint, string? rowVersionBase64)
    {
        if (string.IsNullOrWhiteSpace(rowVersionBase64)) return;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(rowVersionBase64); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Invalid row version."); }
        Entry(complaint).Property(c => c.RowVersion).OriginalValue = bytes;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("This record was changed by someone else. Reload it and try again.", "concurrency_conflict");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new ConflictException("This action conflicts with an existing record (it may already have been performed).", "duplicate");
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        var b = builder;

        b.HasSequence<long>(ComplaintNumberSequence).StartsAt(1).IncrementsBy(1);

        b.Entity<ApplicationUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(100).IsRequired();
            e.HasOne(u => u.Department).WithMany().HasForeignKey(u => u.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.Property(t => t.Id).ValueGeneratedNever();
            e.Property(t => t.TokenHash).HasMaxLength(128).IsRequired();
            e.Property(t => t.ReplacedByHash).HasMaxLength(128);
            e.Property(t => t.RevokedReason).HasMaxLength(50);
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.FamilyId);
            e.HasIndex(t => t.UserId);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PortalTicket>(e =>
        {
            e.Property(t => t.Id).ValueGeneratedNever();
            e.Property(t => t.TokenHash).HasMaxLength(128).IsRequired();
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.ExpiresAt);
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Department>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20).IsRequired();
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<Ward>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20).IsRequired();
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<ResolutionPolicy>(e => e.HasIndex(x => x.Priority).IsUnique());

        b.Entity<Complaint>(e =>
        {
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.ComplaintNumber).HasMaxLength(20).IsRequired();
            e.Property(c => c.Title).HasMaxLength(150).IsRequired();
            e.Property(c => c.Description).HasMaxLength(2000).IsRequired();
            e.Property(c => c.AddressText).HasMaxLength(300);
            e.Property(c => c.RejectionReason).HasMaxLength(500);
            e.Property(c => c.RowVersion).IsRowVersion();
            e.HasIndex(c => c.ComplaintNumber).IsUnique();
            e.HasIndex(c => new { c.DepartmentId, c.Status });
            e.HasIndex(c => new { c.CitizenId, c.CreatedAt });
            e.HasIndex(c => new { c.Status, c.DueAt });
            e.HasOne(c => c.Category).WithMany().HasForeignKey(c => c.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Department).WithMany().HasForeignKey(c => c.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Ward).WithMany().HasForeignKey(c => c.WardId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Citizen).WithMany().HasForeignKey(c => c.CitizenId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.HandlingOfficer).WithMany().HasForeignKey(c => c.HandlingOfficerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(c => new { c.HandlingOfficerId, c.Status });
            e.Ignore(c => c.ActiveAssignment);
            e.Ignore(c => c.IsOpen);
        });

        b.Entity<Assignment>(e =>
        {
            e.Property(a => a.Id).ValueGeneratedNever();
            e.Property(a => a.OfficerNote).HasMaxLength(500);
            e.Property(a => a.DeclineReason).HasMaxLength(500);
            e.Property(a => a.SubmissionNote).HasMaxLength(1000);
            e.Property(a => a.ReviewNote).HasMaxLength(1000);
            e.HasOne(a => a.Complaint).WithMany(c => c.Assignments).HasForeignKey(a => a.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Worker).WithMany().HasForeignKey(a => a.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(a => new { a.WorkerId, a.Status });
            // "One active assignment per complaint" is enforced by the aggregate and protected against concurrent
            // requests by the Complaint rowversion (every assignment change also updates the complaint row).
            e.HasIndex(a => new { a.ComplaintId, a.Status });
            e.Ignore(a => a.IsActive);
        });

        b.Entity<WorkLog>(e =>
        {
            e.Property(w => w.Id).ValueGeneratedNever();
            e.Property(w => w.Note).HasMaxLength(1000).IsRequired();
            e.HasOne<Assignment>().WithMany(a => a.WorkLogs).HasForeignKey(w => w.AssignmentId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ComplaintPhoto>(e =>
        {
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.StorageKey).HasMaxLength(200).IsRequired();
            e.Property(p => p.ContentType).HasMaxLength(50).IsRequired();
            e.HasOne<Complaint>().WithMany(c => c.Photos).HasForeignKey(p => p.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(p => p.AssignmentId);
        });

        b.Entity<ComplaintHistory>(e =>
        {
            e.Property(h => h.Id).ValueGeneratedNever();
            e.Property(h => h.ActorRole).HasMaxLength(30).IsRequired();
            e.Property(h => h.Note).HasMaxLength(500);
            e.HasOne<Complaint>().WithMany(c => c.History).HasForeignKey(h => h.ComplaintId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ReopenRequest>(e =>
        {
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.Reason).HasMaxLength(1000).IsRequired();
            e.Property(r => r.DecisionNote).HasMaxLength(500);
            e.HasOne(r => r.Complaint).WithMany(c => c.ReopenRequests).HasForeignKey(r => r.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            // At most one pending reopening request per complaint.
            e.HasIndex(r => r.ComplaintId).IsUnique().HasFilter("[Status] = 0").HasDatabaseName("UX_ReopenRequests_OnePendingPerComplaint");
        });

        b.Entity<CitizenCall>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasOne<Complaint>().WithMany(c => c.Calls).HasForeignKey(x => x.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Officer).WithMany().HasForeignKey(x => x.OfficerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ComplaintId, x.CalledAt });
            e.HasIndex(x => new { x.OfficerId, x.CalledAt });
        });

        b.Entity<AuditEvent>(e =>
        {
            e.Property(a => a.EventType).HasMaxLength(64).IsRequired();
            e.Property(a => a.ActorRole).HasMaxLength(30);
            e.Property(a => a.EntityType).HasMaxLength(50);
            e.Property(a => a.EntityId).HasMaxLength(64);
            e.Property(a => a.Details).HasMaxLength(2000);
            e.HasIndex(a => a.OccurredAt);
            e.HasIndex(a => a.EventType);
        });
    }
}
