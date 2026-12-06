namespace InfraPulse.Domain.Entities;

/// <summary>Who performed an action (identity + role at the time of the action).</summary>
public readonly record struct Actor(Guid Id, string Role);

/// <summary>
/// Complaint aggregate root. All lifecycle transitions go through the methods on this class so the
/// state machine is enforced in one place, independent of the API, Portal or persistence layer.
/// </summary>
public class Complaint
{
    public const int MaxCitizenReopens = 2;
    public static readonly TimeSpan ReopenWindow = TimeSpan.FromDays(14);

    public Guid Id { get; set; }
    public required string ComplaintNumber { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }

    public int CategoryId { get; set; }
    public Category? Category { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int WardId { get; set; }
    public Ward? Ward { get; set; }

    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? AddressText { get; set; }

    public ComplaintStatus Status { get; set; }
    public Priority? Priority { get; set; }

    public Guid CitizenId { get; set; }
    public ApplicationUser? Citizen { get; set; }

    /// <summary>Officer responsible for following up with the citizen (assigned by an administrator).</summary>
    public Guid? HandlingOfficerId { get; set; }
    public ApplicationUser? HandlingOfficer { get; set; }
    public DateTimeOffset? HandlingOfficerAssignedAt { get; set; }

    public Guid? VerifiedById { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? LastReopenedAt { get; set; }
    public int ReopenCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>SQL Server rowversion used for optimistic concurrency.</summary>
    public byte[] RowVersion { get; set; } = [];

    public List<Assignment> Assignments { get; set; } = [];
    public List<ComplaintPhoto> Photos { get; set; } = [];
    public List<ComplaintHistory> History { get; set; } = [];
    public List<ReopenRequest> ReopenRequests { get; set; } = [];
    public List<CitizenCall> Calls { get; set; } = [];

    public Assignment? ActiveAssignment => Assignments.SingleOrDefault(a => a.IsActive);

    public bool IsOpen => Status is not (ComplaintStatus.Resolved or ComplaintStatus.Rejected);

    public bool IsOverdue(DateTimeOffset now) => IsOpen && DueAt is { } due && now > due;

    // ------------------------------------------------------------------ creation

    public static Complaint Create(
        string complaintNumber, string title, string description,
        Category category, int wardId, double latitude, double longitude, string? addressText,
        Actor citizen, DateTimeOffset now)
    {
        if (citizen.Role != Roles.Citizen)
            throw new DomainException("role_not_allowed", "Only citizens can submit complaints.");

        var complaint = new Complaint
        {
            Id = Guid.CreateVersion7(),
            ComplaintNumber = complaintNumber,
            Title = title.Trim(),
            Description = description.Trim(),
            CategoryId = category.Id,
            DepartmentId = category.DepartmentId,
            WardId = wardId,
            // Store at ~1 m precision; finer precision adds no operational value and increases privacy risk.
            Latitude = Math.Round(latitude, 5),
            Longitude = Math.Round(longitude, 5),
            AddressText = string.IsNullOrWhiteSpace(addressText) ? null : addressText.Trim(),
            Status = ComplaintStatus.Submitted,
            CitizenId = citizen.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };
        complaint.Record(null, ComplaintStatus.Submitted, citizen, null, now);
        return complaint;
    }

    // ------------------------------------------------------------------ officer: verification

    public void Verify(Actor officer, Priority priority, int resolutionHours, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        RequireStatus(ComplaintStatus.Submitted);
        Priority = priority;
        VerifiedById = officer.Id;
        VerifiedAt = now;
        DueAt = now.AddHours(resolutionHours);
        Transition(ComplaintStatus.Verified, officer, null, now);
    }

    public void Reject(Actor officer, string reason, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        RequireStatus(ComplaintStatus.Submitted);
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("reason_required", "A rejection reason is required.");
        RejectionReason = reason.Trim();
        VerifiedById = officer.Id;
        VerifiedAt = now;
        Transition(ComplaintStatus.Rejected, officer, RejectionReason, now);
    }

    public void ChangePriority(Actor officer, Priority priority, int resolutionHours, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        if (!IsOpen || Status == ComplaintStatus.Submitted)
            throw new DomainException("invalid_state", "Priority can only be changed on verified, open complaints.");
        if (Priority == priority) return;
        Priority = priority;
        var anchor = LastReopenedAt ?? VerifiedAt ?? now;
        DueAt = anchor.AddHours(resolutionHours);
        UpdatedAt = now;
    }

    /// <summary>Route the complaint to another department. Only allowed before any worker is assigned.</summary>
    public void ChangeDepartment(Actor officer, int departmentId, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        RequireStatus(ComplaintStatus.Submitted, ComplaintStatus.Verified, ComplaintStatus.Reopened);
        if (departmentId == DepartmentId)
            throw new DomainException("no_change", "The complaint already belongs to this department.");
        DepartmentId = departmentId;
        // The handling officer belonged to the old department; the new department's administrator must reassign.
        HandlingOfficerId = null;
        HandlingOfficerAssignedAt = null;
        UpdatedAt = now;
    }

    // ------------------------------------------------------------------ administrator: handling officer (ticket routing)

    /// <summary>
    /// Routes the ticket to a specific officer of the complaint's department. This is an administrative routing action
    /// on a de-identified reference; it grants the administrator no access to complaint content (BR-37).
    /// Department membership and the officer role are validated by the application service.
    /// </summary>
    public void AssignHandlingOfficer(Actor admin, Guid officerId, DateTimeOffset now)
    {
        RequireRole(admin, Roles.Administrator);
        if (Status == ComplaintStatus.Rejected)
            throw new DomainException("invalid_transition", "Rejected complaints are closed and cannot be routed.");
        if (HandlingOfficerId == officerId)
            throw new DomainException("no_change", "This officer already handles the ticket.");
        HandlingOfficerId = officerId;
        HandlingOfficerAssignedAt = now;
        UpdatedAt = now;
    }

    // ------------------------------------------------------------------ officer: calls to the citizen

    /// <summary>
    /// Records a phone call to the citizen. Allowed for the handling officer, or for any officer of the department
    /// while no handling officer has been assigned.
    /// </summary>
    public CitizenCall LogCitizenCall(Actor officer, CallOutcome outcome, string? notes, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        if (!Enum.IsDefined(outcome))
            throw new DomainException("invalid_outcome", "Unknown call outcome.");
        if (HandlingOfficerId is { } handler && handler != officer.Id)
            throw new DomainException("not_handling_officer", "Only the officer handling this ticket can log calls.");
        var call = new CitizenCall
        {
            Id = Guid.CreateVersion7(),
            ComplaintId = Id,
            OfficerId = officer.Id,
            Outcome = outcome,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            CalledAt = now,
        };
        Calls.Add(call);
        UpdatedAt = now;
        return call;
    }

    // ------------------------------------------------------------------ officer: assignment

    /// <summary>Assign (from Verified/Reopened) or reassign (from Assigned/InProgress) a field worker.</summary>
    public Assignment Assign(Guid workerId, Actor officer, string? note, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        ComplaintStatus statusBefore;

        switch (Status)
        {
            case ComplaintStatus.Verified:
            case ComplaintStatus.Reopened:
                if (ActiveAssignment is not null)
                    throw new DomainException("already_assigned", "The complaint already has an active assignment.");
                statusBefore = Status;
                break;

            case ComplaintStatus.Assigned:
            case ComplaintStatus.InProgress:
                var current = ActiveAssignment
                    ?? throw new DomainException("invalid_state", "No active assignment to replace.");
                if (current.WorkerId == workerId)
                    throw new DomainException("same_worker", "The complaint is already assigned to this worker.");
                current.Status = AssignmentStatus.Cancelled;
                current.ReviewedAt = now;
                current.ReviewNote = "Reassigned by officer";
                statusBefore = current.StatusBeforeAssignment;
                break;

            default:
                throw new DomainException("invalid_transition", $"Cannot assign a complaint in status {Status}.");
        }

        var assignment = new Assignment
        {
            Id = Guid.CreateVersion7(),
            ComplaintId = Id,
            WorkerId = workerId,
            AssignedById = officer.Id,
            Status = AssignmentStatus.Pending,
            StatusBeforeAssignment = statusBefore,
            OfficerNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            AssignedAt = now,
        };
        Assignments.Add(assignment);

        var wasReassignment = Status is ComplaintStatus.Assigned or ComplaintStatus.InProgress;
        Transition(ComplaintStatus.Assigned, officer, wasReassignment ? "Reassigned" : null, now, allowSame: true);
        return assignment;
    }

    // ------------------------------------------------------------------ field worker

    public void AcceptAssignment(Guid assignmentId, Actor worker, DateTimeOffset now)
    {
        var a = RequireWorkerAssignment(assignmentId, worker, AssignmentStatus.Pending);
        a.Status = AssignmentStatus.Accepted;
        a.RespondedAt = now;
        UpdatedAt = now;
    }

    public void DeclineAssignment(Guid assignmentId, Actor worker, string reason, DateTimeOffset now)
    {
        var a = RequireWorkerAssignment(assignmentId, worker, AssignmentStatus.Pending);
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("reason_required", "A decline reason is required.");
        a.Status = AssignmentStatus.Declined;
        a.RespondedAt = now;
        a.DeclineReason = reason.Trim();
        // Preserve pre-assignment status: the complaint goes back to Verified or Reopened.
        Transition(a.StatusBeforeAssignment, worker, "Assignment declined", now);
    }

    public void StartWork(Guid assignmentId, Actor worker, DateTimeOffset now)
    {
        var a = RequireWorkerAssignment(assignmentId, worker, AssignmentStatus.Accepted);
        RequireStatus(ComplaintStatus.Assigned);
        a.Status = AssignmentStatus.InProgress;
        a.StartedAt = now;
        Transition(ComplaintStatus.InProgress, worker, null, now);
    }

    public void SubmitForReview(Guid assignmentId, Actor worker, string? note, DateTimeOffset now)
    {
        var a = RequireWorkerAssignment(assignmentId, worker, AssignmentStatus.InProgress);
        RequireStatus(ComplaintStatus.InProgress);
        if (!Photos.Any(p => p.AssignmentId == a.Id && p.Kind == PhotoKind.After))
            throw new DomainException("evidence_required", "At least one 'after' photo is required before submitting for review.");
        a.Status = AssignmentStatus.Submitted;
        a.SubmittedAt = now;
        a.SubmissionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Transition(ComplaintStatus.PendingReview, worker, null, now);
    }

    /// <summary>Evidence uploads are only permitted while the worker is actively working the assignment.</summary>
    public void EnsureCanUploadEvidence(Guid assignmentId, Actor worker)
        => RequireWorkerAssignment(assignmentId, worker, AssignmentStatus.Accepted, AssignmentStatus.InProgress);

    public void EnsureCanAddWorkLog(Guid assignmentId, Actor worker)
        => RequireWorkerAssignment(assignmentId, worker, AssignmentStatus.Accepted, AssignmentStatus.InProgress, AssignmentStatus.Submitted);

    // ------------------------------------------------------------------ officer: completion review

    public void ReviewCompletion(Actor officer, bool approve, string? note, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        RequireStatus(ComplaintStatus.PendingReview);
        var a = ActiveAssignment;
        if (a is not { Status: AssignmentStatus.Submitted })
            throw new DomainException("invalid_state", "There is no submitted work to review.");

        a.ReviewedAt = now;
        a.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        if (approve)
        {
            a.Status = AssignmentStatus.Completed;
            ResolvedAt = now;
            Transition(ComplaintStatus.Resolved, officer, null, now);
        }
        else
        {
            if (a.ReviewNote is null)
                throw new DomainException("reason_required", "A note is required when returning work.");
            a.Status = AssignmentStatus.InProgress;
            a.ReturnCount++;
            Transition(ComplaintStatus.InProgress, officer, "Returned for rework", now);
        }
    }

    // ------------------------------------------------------------------ reopening

    public ReopenRequest RequestReopen(Actor citizen, string reason, DateTimeOffset now)
    {
        RequireRole(citizen, Roles.Citizen);
        if (citizen.Id != CitizenId)
            throw new DomainException("not_owner", "Only the reporting citizen can request reopening.");
        RequireStatus(ComplaintStatus.Resolved);
        if (ResolvedAt is not { } resolved || now - resolved > ReopenWindow)
            throw new DomainException("reopen_window_closed", $"Reopening can only be requested within {ReopenWindow.TotalDays} days of resolution.");
        if (ReopenCount >= MaxCitizenReopens)
            throw new DomainException("reopen_limit", $"A complaint can be reopened at most {MaxCitizenReopens} times.");
        if (ReopenRequests.Any(r => r.Status == ReopenRequestStatus.Pending))
            throw new DomainException("duplicate_request", "A reopening request is already pending.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("reason_required", "A reason is required.");

        var request = new ReopenRequest
        {
            Id = Guid.CreateVersion7(),
            ComplaintId = Id,
            CitizenId = citizen.Id,
            Reason = reason.Trim(),
            Status = ReopenRequestStatus.Pending,
            CreatedAt = now,
        };
        ReopenRequests.Add(request);
        UpdatedAt = now;
        return request;
    }

    public void DecideReopenRequest(Guid requestId, Actor officer, bool approve, string? note, int resolutionHours, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        var request = ReopenRequests.SingleOrDefault(r => r.Id == requestId)
            ?? throw new DomainException("not_found", "Reopen request not found.");
        if (request.Status != ReopenRequestStatus.Pending)
            throw new DomainException("already_decided", "This reopening request has already been decided.");

        request.DecidedById = officer.Id;
        request.DecidedAt = now;
        request.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        if (approve)
        {
            request.Status = ReopenRequestStatus.Approved;
            Reopen(officer, "Reopened at citizen request", resolutionHours, now);
        }
        else
        {
            if (request.DecisionNote is null)
                throw new DomainException("reason_required", "A note is required when declining a reopening request.");
            request.Status = ReopenRequestStatus.Rejected;
            UpdatedAt = now;
        }
    }

    /// <summary>Officer-initiated reopening of a resolved complaint.</summary>
    public void Reopen(Actor officer, string reason, int resolutionHours, DateTimeOffset now)
    {
        RequireRole(officer, Roles.Officer);
        RequireStatus(ComplaintStatus.Resolved);
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("reason_required", "A reason is required to reopen.");
        ReopenCount++;
        ResolvedAt = null;
        LastReopenedAt = now;
        DueAt = now.AddHours(resolutionHours);
        Transition(ComplaintStatus.Reopened, officer, reason.Trim(), now);
    }

    // ------------------------------------------------------------------ helpers

    private Assignment RequireWorkerAssignment(Guid assignmentId, Actor worker, params AssignmentStatus[] allowed)
    {
        RequireRole(worker, Roles.FieldWorker);
        var a = Assignments.SingleOrDefault(x => x.Id == assignmentId)
            ?? throw new DomainException("not_found", "Assignment not found.");
        if (a.WorkerId != worker.Id)
            throw new DomainException("not_assignee", "This assignment belongs to another worker.");
        if (!allowed.Contains(a.Status))
            throw new DomainException("invalid_transition", $"Action not allowed while the assignment is {a.Status}.");
        return a;
    }

    private void RequireStatus(params ComplaintStatus[] allowed)
    {
        if (!allowed.Contains(Status))
            throw new DomainException("invalid_transition", $"Action not allowed while the complaint is {Status}.");
    }

    private static void RequireRole(Actor actor, string role)
    {
        if (actor.Role != role)
            throw new DomainException("role_not_allowed", $"Only the {role} role may perform this action.");
    }

    private void Transition(ComplaintStatus to, Actor actor, string? note, DateTimeOffset now, bool allowSame = false)
    {
        if (to == Status && !allowSame)
            throw new DomainException("invalid_transition", $"Complaint is already {Status}.");
        var from = Status;
        Status = to;
        UpdatedAt = now;
        Record(from, to, actor, note, now);
    }

    private void Record(ComplaintStatus? from, ComplaintStatus to, Actor actor, string? note, DateTimeOffset now) =>
        History.Add(new ComplaintHistory
        {
            Id = Guid.CreateVersion7(),
            ComplaintId = Id,
            FromStatus = from,
            ToStatus = to,
            ActorId = actor.Id,
            ActorRole = actor.Role,
            Note = note,
            OccurredAt = now,
        });
}
