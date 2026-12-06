using InfraPulse.Domain;
using InfraPulse.Domain.Entities;

namespace InfraPulse.UnitTests;

public class ComplaintLifecycleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Actor Citizen = new(Guid.NewGuid(), Roles.Citizen);
    private static readonly Actor Officer = new(Guid.NewGuid(), Roles.Officer);
    private static readonly Actor Worker = new(Guid.NewGuid(), Roles.FieldWorker);
    private static readonly Actor Worker2 = new(Guid.NewGuid(), Roles.FieldWorker);
    private static readonly Category Pothole = new() { Id = 1, Name = "Pothole", DepartmentId = 7 };

    private static Complaint NewComplaint() =>
        Complaint.Create("IP-2026-000001", "Deep pothole", "Synthetic description text", Pothole, 3, 21.1234567, 79.0987654, null, Citizen, T0);

    private static Complaint Verified()
    {
        var c = NewComplaint();
        c.Verify(Officer, Priority.High, 72, T0.AddHours(1));
        return c;
    }

    private static (Complaint C, Assignment A) InProgress()
    {
        var c = Verified();
        var a = c.Assign(Worker.Id, Officer, null, T0.AddHours(2));
        c.AcceptAssignment(a.Id, Worker, T0.AddHours(3));
        c.StartWork(a.Id, Worker, T0.AddHours(4));
        return (c, a);
    }

    private static void AddAfterPhoto(Complaint c, Assignment a) =>
        c.Photos.Add(new ComplaintPhoto { Id = Guid.NewGuid(), AssignmentId = a.Id, Kind = PhotoKind.After, StorageKey = "k", ContentType = "image/jpeg" });

    private static Complaint Resolved(DateTimeOffset at)
    {
        var (c, a) = InProgress();
        AddAfterPhoto(c, a);
        c.SubmitForReview(a.Id, Worker, null, at.AddHours(-1));
        c.ReviewCompletion(Officer, true, null, at);
        return c;
    }

    [Fact]
    public void Create_sets_submitted_status_routes_to_category_department_and_rounds_location()
    {
        var c = NewComplaint();
        Assert.Equal(ComplaintStatus.Submitted, c.Status);
        Assert.Equal(7, c.DepartmentId);
        Assert.Equal(21.12346, c.Latitude);
        Assert.Equal(79.09877, c.Longitude);
        var h = Assert.Single(c.History);
        Assert.Null(h.FromStatus);
        Assert.Equal(ComplaintStatus.Submitted, h.ToStatus);
    }

    [Fact]
    public void Only_citizens_can_create_complaints()
    {
        var ex = Assert.Throws<DomainException>(() =>
            Complaint.Create("IP-2026-000002", "t", "d", Pothole, 1, 21, 79, null, Officer, T0));
        Assert.Equal("role_not_allowed", ex.Code);
    }

    [Fact]
    public void Verify_sets_priority_and_due_date_from_policy()
    {
        var c = Verified();
        Assert.Equal(ComplaintStatus.Verified, c.Status);
        Assert.Equal(Priority.High, c.Priority);
        Assert.Equal(T0.AddHours(73), c.DueAt);
    }

    [Fact]
    public void Verify_twice_is_rejected_as_duplicate_action()
    {
        var c = Verified();
        var ex = Assert.Throws<DomainException>(() => c.Verify(Officer, Priority.Low, 10, T0.AddHours(2)));
        Assert.Equal("invalid_transition", ex.Code);
    }

    [Fact]
    public void Reject_requires_reason_and_is_terminal()
    {
        var c = NewComplaint();
        Assert.Throws<DomainException>(() => c.Reject(Officer, " ", T0));
        c.Reject(Officer, "Duplicate", T0.AddHours(1));
        Assert.Equal(ComplaintStatus.Rejected, c.Status);
        Assert.False(c.IsOpen);
        Assert.Throws<DomainException>(() => c.Assign(Worker.Id, Officer, null, T0.AddHours(2)));
    }

    [Fact]
    public void Citizen_cannot_verify()
    {
        var c = NewComplaint();
        Assert.Equal("role_not_allowed", Assert.Throws<DomainException>(() => c.Verify(Citizen, Priority.Low, 1, T0)).Code);
    }

    [Fact]
    public void Cannot_assign_unverified_complaint()
    {
        var c = NewComplaint();
        Assert.Throws<DomainException>(() => c.Assign(Worker.Id, Officer, null, T0));
    }

    [Fact]
    public void Decline_restores_pre_assignment_status()
    {
        var c = Verified();
        var a = c.Assign(Worker.Id, Officer, null, T0.AddHours(2));
        Assert.Equal(ComplaintStatus.Assigned, c.Status);
        Assert.Equal(ComplaintStatus.Verified, a.StatusBeforeAssignment);

        c.DeclineAssignment(a.Id, Worker, "Not available", T0.AddHours(3));
        Assert.Equal(ComplaintStatus.Verified, c.Status);
        Assert.Equal(AssignmentStatus.Declined, a.Status);
        Assert.Null(c.ActiveAssignment);
    }

    [Fact]
    public void Decline_after_reopen_restores_reopened_status()
    {
        var c = Resolved(T0.AddDays(1));
        c.Reopen(Officer, "Recurred", 72, T0.AddDays(2));
        var a = c.Assign(Worker2.Id, Officer, null, T0.AddDays(2).AddHours(1));
        c.DeclineAssignment(a.Id, Worker2, "Out of area", T0.AddDays(2).AddHours(2));
        Assert.Equal(ComplaintStatus.Reopened, c.Status);
    }

    [Fact]
    public void Reassignment_cancels_previous_assignment_and_keeps_single_active()
    {
        var (c, first) = InProgress();
        var second = c.Assign(Worker2.Id, Officer, "Reassigned", T0.AddHours(5));
        Assert.Equal(AssignmentStatus.Cancelled, first.Status);
        Assert.Same(second, c.ActiveAssignment);
        Assert.Equal(ComplaintStatus.Assigned, c.Status);
        Assert.Equal(ComplaintStatus.Verified, second.StatusBeforeAssignment);
        Assert.Single(c.Assignments, x => x.IsActive);
    }

    [Fact]
    public void Reassigning_to_same_worker_is_rejected()
    {
        var c = Verified();
        c.Assign(Worker.Id, Officer, null, T0.AddHours(2));
        Assert.Equal("same_worker", Assert.Throws<DomainException>(() => c.Assign(Worker.Id, Officer, null, T0.AddHours(3))).Code);
    }

    [Fact]
    public void Other_worker_cannot_act_on_assignment()
    {
        var c = Verified();
        var a = c.Assign(Worker.Id, Officer, null, T0.AddHours(2));
        Assert.Equal("not_assignee", Assert.Throws<DomainException>(() => c.AcceptAssignment(a.Id, Worker2, T0.AddHours(3))).Code);
    }

    [Fact]
    public void Start_requires_acceptance()
    {
        var c = Verified();
        var a = c.Assign(Worker.Id, Officer, null, T0.AddHours(2));
        Assert.Throws<DomainException>(() => c.StartWork(a.Id, Worker, T0.AddHours(3)));
    }

    [Fact]
    public void Submit_requires_after_photo_evidence()
    {
        var (c, a) = InProgress();
        Assert.Equal("evidence_required", Assert.Throws<DomainException>(() => c.SubmitForReview(a.Id, Worker, null, T0.AddHours(5))).Code);
        AddAfterPhoto(c, a);
        c.SubmitForReview(a.Id, Worker, "done", T0.AddHours(5));
        Assert.Equal(ComplaintStatus.PendingReview, c.Status);
        Assert.Equal(AssignmentStatus.Submitted, a.Status);
    }

    [Fact]
    public void Return_for_rework_requires_note_and_goes_back_to_in_progress()
    {
        var (c, a) = InProgress();
        AddAfterPhoto(c, a);
        c.SubmitForReview(a.Id, Worker, null, T0.AddHours(5));
        Assert.Throws<DomainException>(() => c.ReviewCompletion(Officer, false, null, T0.AddHours(6)));
        c.ReviewCompletion(Officer, false, "Edges not sealed", T0.AddHours(6));
        Assert.Equal(ComplaintStatus.InProgress, c.Status);
        Assert.Equal(AssignmentStatus.InProgress, a.Status);
        Assert.Equal(1, a.ReturnCount);
    }

    [Fact]
    public void Approve_resolves_complaint()
    {
        var c = Resolved(T0.AddDays(1));
        Assert.Equal(ComplaintStatus.Resolved, c.Status);
        Assert.Equal(T0.AddDays(1), c.ResolvedAt);
        Assert.False(c.IsOverdue(T0.AddYears(1)));
        Assert.Equal(AssignmentStatus.Completed, c.Assignments.Single().Status);
    }

    [Fact]
    public void Overdue_when_open_past_due_date()
    {
        var c = Verified();
        Assert.False(c.IsOverdue(T0.AddHours(72)));
        Assert.True(c.IsOverdue(T0.AddHours(74)));
    }

    [Fact]
    public void Citizen_reopen_request_rules_window_owner_duplicate_and_limit()
    {
        var resolvedAt = T0.AddDays(1);
        var c = Resolved(resolvedAt);

        var stranger = new Actor(Guid.NewGuid(), Roles.Citizen);
        Assert.Equal("not_owner", Assert.Throws<DomainException>(() => c.RequestReopen(stranger, "Still broken", resolvedAt.AddDays(1))).Code);
        Assert.Equal("reopen_window_closed", Assert.Throws<DomainException>(() => c.RequestReopen(Citizen, "Still broken", resolvedAt.AddDays(15))).Code);

        var r = c.RequestReopen(Citizen, "Still broken", resolvedAt.AddDays(1));
        Assert.Equal("duplicate_request", Assert.Throws<DomainException>(() => c.RequestReopen(Citizen, "Again", resolvedAt.AddDays(1))).Code);

        c.DecideReopenRequest(r.Id, Officer, true, null, 72, resolvedAt.AddDays(2));
        Assert.Equal(ComplaintStatus.Reopened, c.Status);
        Assert.Equal(1, c.ReopenCount);
        Assert.Null(c.ResolvedAt);
        Assert.Equal(resolvedAt.AddDays(2).AddHours(72), c.DueAt);
    }

    [Fact]
    public void Reopen_limit_is_enforced_for_citizen_requests()
    {
        var c = Resolved(T0.AddDays(1));
        c.ReopenCount = Complaint.MaxCitizenReopens;
        Assert.Equal("reopen_limit", Assert.Throws<DomainException>(() => c.RequestReopen(Citizen, "Broken again", T0.AddDays(2))).Code);
    }

    [Fact]
    public void Declining_reopen_request_requires_note_and_keeps_resolved()
    {
        var c = Resolved(T0.AddDays(1));
        var r = c.RequestReopen(Citizen, "Still broken", T0.AddDays(2));
        Assert.Throws<DomainException>(() => c.DecideReopenRequest(r.Id, Officer, false, null, 72, T0.AddDays(3)));
        c.DecideReopenRequest(r.Id, Officer, false, "Inspected, fixed", 72, T0.AddDays(3));
        Assert.Equal(ComplaintStatus.Resolved, c.Status);
        Assert.Equal(ReopenRequestStatus.Rejected, r.Status);
        Assert.Throws<DomainException>(() => c.DecideReopenRequest(r.Id, Officer, true, null, 72, T0.AddDays(3)));
    }

    [Fact]
    public void Department_change_only_before_assignment()
    {
        var c = Verified();
        c.ChangeDepartment(Officer, 9, T0.AddHours(2));
        Assert.Equal(9, c.DepartmentId);
        c.Assign(Worker.Id, Officer, null, T0.AddHours(3));
        Assert.Throws<DomainException>(() => c.ChangeDepartment(Officer, 7, T0.AddHours(4)));
    }

    [Fact]
    public void Priority_change_recomputes_due_date_from_verification()
    {
        var c = Verified();
        c.ChangePriority(Officer, Priority.Critical, 24, T0.AddHours(5));
        Assert.Equal(T0.AddHours(1).AddHours(24), c.DueAt);
    }

    [Fact]
    public void History_records_every_transition_in_order()
    {
        var c = Resolved(T0.AddDays(1));
        Assert.Equal(
            [ComplaintStatus.Submitted, ComplaintStatus.Verified, ComplaintStatus.Assigned, ComplaintStatus.InProgress, ComplaintStatus.PendingReview, ComplaintStatus.Resolved],
            c.History.Select(h => h.ToStatus));
    }
}
