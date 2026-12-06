using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Portal.Controllers;

public sealed record QueueViewModel(OfficerDashboardDto Dashboard, PagedResult<ComplaintSummaryDto> Page, OfficerQueueQuery Query, LookupsDto Lookups);
public sealed record DetailViewModel(OfficerComplaintDetailDto Complaint, IReadOnlyList<EligibleWorkerDto> Workers, LookupsDto Lookups);

/// <summary>Officer operations: queue, complaint actions and reopening decisions. All rules live in the shared services.</summary>
[Authorize(Roles = Roles.Officer)]
public sealed class OperationsController(OfficerService officer, LookupService lookups) : Controller
{
    public async Task<IActionResult> Index([FromQuery] OfficerQueueQuery query, CancellationToken ct) =>
        View(new QueueViewModel(await officer.GetDashboardAsync(ct), await officer.GetQueueAsync(query, ct), query, await lookups.GetAsync(false, ct)));

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        try
        {
            var complaint = await officer.GetDetailAsync(id, ct);
            var workers = complaint.Status is ComplaintStatus.Verified or ComplaintStatus.Reopened or ComplaintStatus.Assigned or ComplaintStatus.InProgress
                ? await officer.GetEligibleWorkersAsync(id, ct) : [];
            return View(new DetailViewModel(complaint, workers, await lookups.GetAsync(false, ct)));
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    public Task<IActionResult> Verify(Guid id, Priority priority, string? rowVersion, CancellationToken ct) =>
        Act(id, "Complaint verified.", () => officer.VerifyAsync(id, new VerifyRequest(priority, rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Reject(Guid id, string reason, string? rowVersion, CancellationToken ct) =>
        Act(id, "Complaint rejected.", () => officer.RejectAsync(id, new RejectRequest(reason, rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Priority(Guid id, Priority priority, string? rowVersion, CancellationToken ct) =>
        Act(id, "Priority updated.", () => officer.ChangePriorityAsync(id, new ChangePriorityRequest(priority, rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Assign(Guid id, Guid workerId, string? note, string? rowVersion, CancellationToken ct) =>
        Act(id, "Field worker assigned.", () => officer.AssignAsync(id, new AssignRequest(workerId, note, rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Review(Guid id, bool approve, string? note, string? rowVersion, CancellationToken ct) =>
        Act(id, approve ? "Completion approved; complaint resolved." : "Work returned for rework.",
            () => officer.ReviewAsync(id, new ReviewRequest(approve, note, rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> Reopen(Guid id, string reason, string? rowVersion, CancellationToken ct) =>
        Act(id, "Complaint reopened.", () => officer.ReopenAsync(id, new OfficerReopenRequest(reason, rowVersion), ct));

    [HttpPost]
    public Task<IActionResult> LogCall(Guid id, CallOutcome outcome, string? notes, CancellationToken ct) =>
        Act(id, "Call logged.", () => officer.LogCallAsync(id, new LogCallRequest(outcome, notes), ct));

    /// <summary>Streams a complaint photo after the same object-level check the API applies.</summary>
    public async Task<IActionResult> Photo(Guid id, [FromServices] PhotoService photos, CancellationToken ct)
    {
        try
        {
            var (content, contentType) = await photos.OpenAsync(id, ct);
            return File(content, contentType);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
    }

    public async Task<IActionResult> ReopenRequests(CancellationToken ct) =>
        View(await officer.GetReopenRequestsAsync(ReopenRequestStatus.Pending, ct));

    [HttpPost]
    public async Task<IActionResult> Decide(Guid requestId, bool approve, string? note, CancellationToken ct)
    {
        try
        {
            await officer.DecideReopenRequestAsync(requestId, new DecideReopenRequest(approve, note), ct);
            TempData["Success"] = approve ? "Reopening approved." : "Reopening request declined.";
        }
        catch (AppException ex)
        {
            TempData["Error"] = Describe(ex);
        }
        return RedirectToAction(nameof(ReopenRequests));
    }

    private async Task<IActionResult> Act(Guid id, string success, Func<Task> action)
    {
        try
        {
            await action();
            TempData["Success"] = success;
        }
        catch (AppException ex)
        {
            TempData["Error"] = Describe(ex);
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    private static string Describe(AppException ex) => ex is ValidationException v
        ? string.Join(" ", v.Errors.SelectMany(e => e.Value))
        : ex.Message;
}
