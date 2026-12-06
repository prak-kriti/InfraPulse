namespace InfraPulse.Domain.Entities;

public class Assignment
{
    public static readonly AssignmentStatus[] ActiveStatuses =
        [AssignmentStatus.Pending, AssignmentStatus.Accepted, AssignmentStatus.InProgress, AssignmentStatus.Submitted];

    public Guid Id { get; set; }
    public Guid ComplaintId { get; set; }
    public Complaint? Complaint { get; set; }

    public Guid WorkerId { get; set; }
    public ApplicationUser? Worker { get; set; }
    public Guid AssignedById { get; set; }

    public AssignmentStatus Status { get; set; }

    /// <summary>Complaint status before this assignment (Verified or Reopened); restored if the worker declines.</summary>
    public ComplaintStatus StatusBeforeAssignment { get; set; }

    public string? OfficerNote { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
    public DateTimeOffset? RespondedAt { get; set; }
    public string? DeclineReason { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public string? SubmissionNote { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public int ReturnCount { get; set; }

    public List<WorkLog> WorkLogs { get; set; } = [];

    public bool IsActive => ActiveStatuses.Contains(Status);
}

public class WorkLog
{
    public Guid Id { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid AuthorId { get; set; }
    public required string Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class ComplaintPhoto
{
    public Guid Id { get; set; }
    public Guid ComplaintId { get; set; }
    public Guid? AssignmentId { get; set; }
    public PhotoKind Kind { get; set; }
    public required string StorageKey { get; set; }
    public required string ContentType { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public long SizeBytes { get; set; }
    public Guid UploadedById { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

public class ComplaintHistory
{
    public Guid Id { get; set; }
    public Guid ComplaintId { get; set; }
    public ComplaintStatus? FromStatus { get; set; }
    public ComplaintStatus ToStatus { get; set; }
    public Guid ActorId { get; set; }
    public required string ActorRole { get; set; }

    /// <summary>Short public note (e.g. rejection reason). Must never contain staff personal data.</summary>
    public string? Note { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public class ReopenRequest
{
    public Guid Id { get; set; }
    public Guid ComplaintId { get; set; }
    public Complaint? Complaint { get; set; }
    public Guid CitizenId { get; set; }
    public required string Reason { get; set; }
    public ReopenRequestStatus Status { get; set; }
    public Guid? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Security / accountability audit record. Contains identifiers only — never complaint content or personal data.</summary>
public class AuditEvent
{
    public long Id { get; set; }
    public required string EventType { get; set; }
    public Guid? ActorId { get; set; }
    public string? ActorRole { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

/// <summary>
/// A phone call made by the handling officer to the citizen about a complaint (call log only; no telephony
/// integration in v1). Notes are internal to the department and never shown to the citizen or administrator.
/// </summary>
public class CitizenCall
{
    public Guid Id { get; set; }
    public Guid ComplaintId { get; set; }
    public Guid OfficerId { get; set; }
    public ApplicationUser? Officer { get; set; }
    public CallOutcome Outcome { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CalledAt { get; set; }
}
