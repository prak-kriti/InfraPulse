using System.Text.Json;
using InfraPulse.Domain.Entities;

namespace InfraPulse.Application.Common;

public static class AuditEvents
{
    public const string LoginSucceeded = "auth.login.succeeded";
    public const string LoginFailed = "auth.login.failed";
    public const string LockedOut = "auth.lockout";
    public const string Registered = "auth.registered";
    public const string PasswordChanged = "auth.password.changed";
    public const string PasswordResetRequested = "auth.password.reset_requested";
    public const string PasswordReset = "auth.password.reset";
    public const string RefreshReuseDetected = "auth.refresh.reuse_detected";
    public const string Logout = "auth.logout";
    public const string PortalSso = "auth.portal.sso";
    public const string AdminBootstrapped = "auth.admin.bootstrapped";

    public const string ComplaintCreated = "complaint.created";
    public const string ComplaintVerified = "complaint.verified";
    public const string ComplaintRejected = "complaint.rejected";
    public const string PriorityChanged = "complaint.priority_changed";
    public const string DepartmentChanged = "complaint.department_changed";
    public const string ComplaintAssigned = "complaint.assigned";
    public const string AssignmentAccepted = "assignment.accepted";
    public const string AssignmentDeclined = "assignment.declined";
    public const string WorkStarted = "assignment.started";
    public const string WorkLogged = "assignment.work_logged";
    public const string WorkSubmitted = "assignment.submitted";
    public const string CompletionApproved = "complaint.completion_approved";
    public const string CompletionReturned = "complaint.completion_returned";
    public const string ReopenRequested = "complaint.reopen_requested";
    public const string ReopenDecided = "complaint.reopen_decided";
    public const string ComplaintReopened = "complaint.reopened";
    public const string PhotoUploaded = "photo.uploaded";

    public const string UserCreated = "admin.user.created";
    public const string UserUpdated = "admin.user.updated";
    public const string RoleChanged = "admin.user.role_changed";
    public const string AdminPasswordReset = "admin.user.password_reset";
    public const string SessionsRevoked = "admin.user.sessions_revoked";
    public const string UserUnlocked = "admin.user.unlocked";
    public const string ProfileUpdated = "auth.profile.updated";
    public const string MasterDataChanged = "admin.master_data.changed";
    public const string PolicyChanged = "admin.policy.changed";
    public const string FixtureImported = "admin.fixture.imported";
    public const string HandlingOfficerAssigned = "admin.ticket.officer_assigned";
    public const string CitizenCalled = "complaint.citizen_called";
}

public interface IAuditLog
{
    /// <summary>Stages an audit event in the current unit of work (saved with the business change).</summary>
    void Add(string eventType, string? entityType = null, string? entityId = null, object? details = null);

    /// <summary>Writes an audit event immediately (for events not tied to another change, e.g. failed logins).</summary>
    Task WriteAsync(string eventType, Guid? actorId, string? actorRole, string? entityType = null, string? entityId = null, object? details = null, CancellationToken ct = default);
}

/// <summary>
/// Audit events intentionally carry identifiers and codes only — never complaint text, names, emails or
/// locations — so administrators can review accountability without operational issue access (BR-37).
/// </summary>
public sealed class AuditLog(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock) : IAuditLog
{
    public void Add(string eventType, string? entityType = null, string? entityId = null, object? details = null) =>
        db.AuditEvents.Add(Build(eventType,
            currentUser.IsAuthenticated ? currentUser.UserId : null,
            currentUser.IsAuthenticated ? currentUser.Role : null,
            entityType, entityId, details));

    public async Task WriteAsync(string eventType, Guid? actorId, string? actorRole, string? entityType = null, string? entityId = null, object? details = null, CancellationToken ct = default)
    {
        db.AuditEvents.Add(Build(eventType, actorId, actorRole, entityType, entityId, details));
        await db.SaveChangesAsync(ct);
    }

    private AuditEvent Build(string eventType, Guid? actorId, string? actorRole, string? entityType, string? entityId, object? details) => new()
    {
        EventType = eventType,
        ActorId = actorId,
        ActorRole = actorRole,
        EntityType = entityType,
        EntityId = entityId,
        Details = details is null ? null : JsonSerializer.Serialize(details),
        OccurredAt = clock.GetUtcNow(),
    };
}
