using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using InfraPulse.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Portal.Controllers;

/// <summary>
/// Field-work section of the Operations Portal: accept or decline assignments, perform field work (start, work log),
/// upload before/after evidence and submit work for review. All rules live in the shared <see cref="WorkerService"/>
/// and <see cref="PhotoService"/>, so workers only ever see their own assignments and never the citizen's identity.
/// </summary>
[Authorize(Roles = Roles.FieldWorker)]
public sealed class WorkController(WorkerService worker, PhotoService photos) : Controller
{
    public async Task<IActionResult> Index(bool all, CancellationToken ct)
    {
        ViewData["All"] = all;
        return View(await worker.ListAsync(!all, ct));
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken ct)
    {
        try
        {
            return View(await worker.GetAsync(id, ct));
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    public Task<IActionResult> Accept(Guid id, CancellationToken ct) =>
        Act(id, "Assignment accepted. Start work when you are on site.", () => worker.AcceptAsync(id, ct));

    [HttpPost]
    public async Task<IActionResult> Decline(Guid id, string reason, CancellationToken ct)
    {
        try
        {
            await worker.DeclineAsync(id, new DeclineRequest(reason), ct);
            TempData["Success"] = "Assignment declined. The officer will reassign it.";
            return RedirectToAction(nameof(Index));
        }
        catch (AppException ex)
        {
            TempData["Error"] = Describe(ex);
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    [HttpPost]
    public Task<IActionResult> Start(Guid id, CancellationToken ct) =>
        Act(id, "Work started.", () => worker.StartAsync(id, ct));

    [HttpPost]
    public Task<IActionResult> Log(Guid id, string note, CancellationToken ct) =>
        Act(id, "Work log added.", () => worker.AddWorkLogAsync(id, new WorkLogRequest(note), ct));

    [HttpPost]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public Task<IActionResult> Evidence(Guid id, PhotoKind kind, IFormFile? file, CancellationToken ct) =>
        Act(id, $"{kind} photo uploaded.", async () =>
        {
            if (file is null || file.Length == 0) throw ValidationException.For("file", "Choose a photo to upload.");
            await using var stream = file.OpenReadStream();
            await photos.UploadWorkPhotoAsync(id, kind, stream, file.Length, ct);
        });

    [HttpPost]
    public Task<IActionResult> Submit(Guid id, string? note, CancellationToken ct) =>
        Act(id, "Work submitted for the officer's review.", () => worker.SubmitAsync(id, new SubmitWorkRequest(note), ct));

    /// <summary>Streams a photo after the same object-level check the API applies (own assignments only).</summary>
    public async Task<IActionResult> Photo(Guid id, CancellationToken ct)
    {
        try
        {
            var (content, contentType) = await photos.OpenAsync(id, ct);
            return File(content, contentType);
        }
        catch (AppException ex) when (ex is NotFoundException or ForbiddenException)
        {
            return NotFound();
        }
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
