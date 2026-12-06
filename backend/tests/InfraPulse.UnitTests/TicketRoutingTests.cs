using InfraPulse.Domain;
using InfraPulse.Domain.Entities;

namespace InfraPulse.UnitTests;

/// <summary>Administrator ticket routing (handling officer) and officer call logging.</summary>
public class TicketRoutingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Actor Citizen = new(Guid.NewGuid(), Roles.Citizen);
    private static readonly Actor Admin = new(Guid.NewGuid(), Roles.Administrator);
    private static readonly Actor Officer = new(Guid.NewGuid(), Roles.Officer);
    private static readonly Actor Officer2 = new(Guid.NewGuid(), Roles.Officer);
    private static readonly Category Pothole = new() { Id = 1, Name = "Pothole", DepartmentId = 7 };

    private static Complaint NewComplaint() =>
        Complaint.Create("IP-2026-000001", "Deep pothole", "Synthetic description text", Pothole, 3, 26.85, 80.95, null, Citizen, T0);

    [Fact]
    public void Administrator_can_route_ticket_to_handling_officer()
    {
        var c = NewComplaint();
        c.AssignHandlingOfficer(Admin, Officer.Id, T0.AddHours(1));
        Assert.Equal(Officer.Id, c.HandlingOfficerId);
        Assert.Equal(T0.AddHours(1), c.HandlingOfficerAssignedAt);
        Assert.Equal(ComplaintStatus.Submitted, c.Status); // routing never changes the lifecycle status
    }

    [Fact]
    public void Only_administrators_route_tickets_and_not_twice_to_same_officer()
    {
        var c = NewComplaint();
        Assert.Equal("role_not_allowed", Assert.Throws<DomainException>(() => c.AssignHandlingOfficer(Officer, Officer.Id, T0)).Code);
        c.AssignHandlingOfficer(Admin, Officer.Id, T0);
        Assert.Equal("no_change", Assert.Throws<DomainException>(() => c.AssignHandlingOfficer(Admin, Officer.Id, T0)).Code);
        c.AssignHandlingOfficer(Admin, Officer2.Id, T0.AddHours(1)); // reassignment is allowed
        Assert.Equal(Officer2.Id, c.HandlingOfficerId);
    }

    [Fact]
    public void Rejected_tickets_cannot_be_routed()
    {
        var c = NewComplaint();
        c.Reject(Officer, "Duplicate report", T0.AddHours(1));
        Assert.Throws<DomainException>(() => c.AssignHandlingOfficer(Admin, Officer.Id, T0.AddHours(2)));
    }

    [Fact]
    public void Handling_officer_logs_calls_and_others_cannot()
    {
        var c = NewComplaint();
        c.AssignHandlingOfficer(Admin, Officer.Id, T0);
        var call = c.LogCitizenCall(Officer, CallOutcome.Answered, "  Confirmed location  ", T0.AddHours(1));
        Assert.Equal("Confirmed location", call.Notes);
        Assert.Equal(c.Id, call.ComplaintId);
        Assert.Single(c.Calls);
        Assert.Equal("not_handling_officer", Assert.Throws<DomainException>(() => c.LogCitizenCall(Officer2, CallOutcome.NoAnswer, null, T0)).Code);
        Assert.Throws<DomainException>(() => c.LogCitizenCall(Citizen, CallOutcome.Answered, null, T0));
    }

    [Fact]
    public void Any_department_officer_may_call_while_ticket_is_unrouted()
    {
        var c = NewComplaint();
        var call = c.LogCitizenCall(Officer2, CallOutcome.CallbackRequested, null, T0);
        Assert.Null(call.Notes);
        Assert.Throws<DomainException>(() => c.LogCitizenCall(Officer2, (CallOutcome)99, null, T0));
    }

    [Fact]
    public void Department_transfer_clears_the_handling_officer()
    {
        var c = NewComplaint();
        c.AssignHandlingOfficer(Admin, Officer.Id, T0);
        c.ChangeDepartment(Officer, 9, T0.AddHours(1));
        Assert.Null(c.HandlingOfficerId);
        Assert.Null(c.HandlingOfficerAssignedAt);
    }
}
