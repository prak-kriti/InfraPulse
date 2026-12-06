using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Api.Controllers;

[ApiController]
[Route("api/lookups")]
[Authorize]
public sealed class LookupsController(LookupService lookups) : ControllerBase
{
    [HttpGet]
    public Task<LookupsDto> Get(CancellationToken ct) => lookups.GetAsync(includeInactive: User.IsInRole(Roles.Administrator), ct);
}

/// <summary>Citizen complaint endpoints. Every query is restricted to the caller's own complaints.</summary>
[ApiController]
[Route("api/complaints")]
[Authorize(Roles = Roles.Citizen)]
public sealed class ComplaintsController(ComplaintService complaints, PhotoService photos) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CitizenComplaintDetailDto>> Create(CreateComplaintRequest request, CancellationToken ct)
    {
        var created = await complaints.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpGet]
    public Task<PagedResult<ComplaintSummaryDto>> List([FromQuery] ComplaintStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => complaints.ListMineAsync(status, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<CitizenComplaintDetailDto> Get(Guid id, CancellationToken ct) => complaints.GetMineAsync(id, ct);

    [HttpPost("{id:guid}/photos")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<PhotoDto>> UploadPhoto(Guid id, IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var photo = await photos.UploadReportPhotoAsync(id, stream, file.Length, ct);
        return StatusCode(StatusCodes.Status201Created, photo);
    }

    [HttpPost("{id:guid}/reopen-requests")]
    public async Task<ActionResult<ReopenRequestDto>> RequestReopen(Guid id, ReopenRequestBody body, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await complaints.RequestReopenAsync(id, body, ct));
}

/// <summary>Serves photos after an object-level access check (citizen owner / department officer / assigned worker).</summary>
[ApiController]
[Route("api/photos")]
[Authorize(Roles = $"{Roles.Citizen},{Roles.Officer},{Roles.FieldWorker}")]
public sealed class PhotosController(PhotoService photos) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var (content, contentType) = await photos.OpenAsync(id, ct);
        Response.Headers.CacheControl = "private, max-age=300";
        return File(content, contentType);
    }
}
