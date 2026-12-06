namespace InfraPulse.Domain;

/// <summary>Complaint lifecycle states (SRS lifecycle). Numeric values are persisted; never renumber.</summary>
public enum ComplaintStatus
{
    Submitted = 0,
    Verified = 1,
    Rejected = 2,
    Assigned = 3,
    InProgress = 4,
    PendingReview = 5,
    Resolved = 6,
    Reopened = 7,
}

public enum Priority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3,
}

/// <summary>Field-worker assignment states. Numeric values are persisted; never renumber.</summary>
public enum AssignmentStatus
{
    Pending = 0,
    Accepted = 1,
    Declined = 2,
    InProgress = 3,
    Submitted = 4,
    Completed = 5,
    Cancelled = 6,
}

public enum PhotoKind
{
    Report = 0,
    Before = 1,
    After = 2,
}

public enum ReopenRequestStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
}

public static class Roles
{
    public const string Citizen = "Citizen";
    public const string Officer = "Officer";
    public const string FieldWorker = "FieldWorker";
    public const string Administrator = "Administrator";

    public static readonly IReadOnlyList<string> All = [Citizen, Officer, FieldWorker, Administrator];

    /// <summary>Roles that belong to a department (staff that perform operational work).</summary>
    public static bool RequiresDepartment(string role) => role is Officer or FieldWorker;
}

/// <summary>Result of an officer's phone call to the citizen about a complaint ticket.</summary>
public enum CallOutcome
{
    Answered = 0,
    NoAnswer = 1,
    Busy = 2,
    WrongNumber = 3,
    CallbackRequested = 4,
}
