using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Api.Controllers;

[ApiController]
[Route("api/officer")]
[Authorize(Roles = Roles.Officer)]
public sealed class OfficerController(OfficerService officer) : ControllerBase
{
    [HttpGet("dashboard")]
    public Task<OfficerDashboardDto> Dashboard(CancellationToken ct) => officer.GetDashboardAsync(ct);

    [HttpGet("complaints")]
    public Task<PagedResult<ComplaintSummaryDto>> Queue([FromQuery] OfficerQueueQuery query, CancellationToken ct) => officer.GetQueueAsync(query, ct);

    [HttpGet("complaints/{id:guid}")]
    public Task<OfficerComplaintDetailDto> Detail(Guid id, CancellationToken ct) => officer.GetDetailAsync(id, ct);

    [HttpGet("complaints/{id:guid}/eligible-workers")]
    public Task<IReadOnlyList<EligibleWorkerDto>> EligibleWorkers(Guid id, CancellationToken ct) => officer.GetEligibleWorkersAsync(id, ct);

    [HttpPost("complaints/{id:guid}/verify")]
    public async Task<IActionResult> Verify(Guid id, VerifyRequest r, CancellationToken ct) { await officer.VerifyAsync(id, r, ct); return NoContent(); }

    [HttpPost("complaints/{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, RejectRequest r, CancellationToken ct) { await officer.RejectAsync(id, r, ct); return NoContent(); }

    [HttpPut("complaints/{id:guid}/priority")]
    public async Task<IActionResult> Priority(Guid id, ChangePriorityRequest r, CancellationToken ct) { await officer.ChangePriorityAsync(id, r, ct); return NoContent(); }

    [HttpPut("complaints/{id:guid}/department")]
    public async Task<IActionResult> Department(Guid id, ChangeDepartmentRequest r, CancellationToken ct) { await officer.ChangeDepartmentAsync(id, r, ct); return NoContent(); }

    [HttpPost("complaints/{id:guid}/assign")]
    public async Task<IActionResult> Assign(Guid id, AssignRequest r, CancellationToken ct) { await officer.AssignAsync(id, r, ct); return NoContent(); }

    [HttpPost("complaints/{id:guid}/review")]
    public async Task<IActionResult> Review(Guid id, ReviewRequest r, CancellationToken ct) { await officer.ReviewAsync(id, r, ct); return NoContent(); }

    [HttpPost("complaints/{id:guid}/reopen")]
    public async Task<IActionResult> Reopen(Guid id, OfficerReopenRequest r, CancellationToken ct) { await officer.ReopenAsync(id, r, ct); return NoContent(); }

    [HttpPost("complaints/{id:guid}/calls")]
    public async Task<ActionResult<CallLogDto>> LogCall(Guid id, LogCallRequest r, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await officer.LogCallAsync(id, r, ct));

    [HttpGet("reopen-requests")]
    public Task<IReadOnlyList<ReopenRequestDto>> ReopenRequests([FromQuery] ReopenRequestStatus? status, CancellationToken ct) => officer.GetReopenRequestsAsync(status, ct);

    [HttpPost("reopen-requests/{id:guid}/decide")]
    public async Task<IActionResult> Decide(Guid id, DecideReopenRequest r, CancellationToken ct) { await officer.DecideReopenRequestAsync(id, r, ct); return NoContent(); }
}

[ApiController]
[Route("api/worker/assignments")]
[Authorize(Roles = Roles.FieldWorker)]
public sealed class WorkerController(WorkerService worker, PhotoService photos) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<WorkerAssignmentSummaryDto>> List([FromQuery] bool activeOnly = true, CancellationToken ct = default) => worker.ListAsync(activeOnly, ct);

    [HttpGet("{id:guid}")]
    public Task<WorkerAssignmentDetailDto> Get(Guid id, CancellationToken ct) => worker.GetAsync(id, ct);

    [HttpPost("{id:guid}/accept")]
    public async Task<IActionResult> Accept(Guid id, CancellationToken ct) { await worker.AcceptAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/decline")]
    public async Task<IActionResult> Decline(Guid id, DeclineRequest r, CancellationToken ct) { await worker.DeclineAsync(id, r, ct); return NoContent(); }

    [HttpPost("{id:guid}/start")]
    public async Task<IActionResult> Start(Guid id, CancellationToken ct) { await worker.StartAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/logs")]
    public async Task<ActionResult<WorkLogDto>> AddLog(Guid id, WorkLogRequest r, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await worker.AddWorkLogAsync(id, r, ct));

    [HttpPost("{id:guid}/photos")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<PhotoDto>> UploadPhoto(Guid id, [FromQuery] PhotoKind kind, IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        return StatusCode(StatusCodes.Status201Created, await photos.UploadWorkPhotoAsync(id, kind, stream, file.Length, ct));
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> Submit(Guid id, SubmitWorkRequest r, CancellationToken ct) { await worker.SubmitAsync(id, r, ct); return NoContent(); }
}

[ApiController]
[Route("api")]
public sealed class InsightsController(InsightsService insights) : ControllerBase
{
    [HttpGet("map/complaints")]
    [Authorize(Roles = $"{Roles.Citizen},{Roles.Officer},{Roles.FieldWorker}")]
    public Task<IReadOnlyList<MapMarkerDto>> Map([FromQuery] ComplaintStatus? status, [FromQuery] int? categoryId, [FromQuery] int? wardId, CancellationToken ct)
        => insights.GetMapAsync(status, categoryId, wardId, ct);

    [HttpGet("analytics/summary")]
    [Authorize(Roles = $"{Roles.Officer},{Roles.Administrator}")]
    public Task<AnalyticsDto> Analytics(CancellationToken ct) => insights.GetAnalyticsAsync(ct);
}
