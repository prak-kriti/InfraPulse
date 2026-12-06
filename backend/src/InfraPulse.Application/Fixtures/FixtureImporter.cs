using System.Text.Json;
using System.Text.Json.Serialization;
using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InfraPulse.Application.Fixtures;

/// <summary>
/// Imports an approved synthetic fixture pack. Complaints are driven through the real domain lifecycle
/// (not inserted with arbitrary states), so imported data always satisfies the same invariants as live data.
/// The import is idempotent: existing codes, emails and (citizen, title) complaints are skipped.
/// </summary>
public sealed class FixtureImporter(
    IAppDbContext db,
    UserManager<ApplicationUser> userManager,
    IComplaintNumberGenerator numbers,
    IImageProcessor images,
    IFileStorage storage,
    IAuditLog audit,
    TimeProvider clock,
    IOptions<ServiceAreaOptions> serviceArea)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static FixturePack Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<FixturePack>(json, JsonOptions) ?? throw ValidationException.For("pack", "Empty fixture pack.");
        }
        catch (JsonException ex)
        {
            throw ValidationException.For("pack", $"Invalid fixture JSON: {ex.Message}");
        }
    }

    /// <summary>
    /// Fixture phone numbers must be obviously fictitious: Indian format "+91 5XXXX XXXXX". Mobile numbers in India
    /// start with 6–9, so this range cannot reach a real subscriber.
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex FictitiousPhone = new(@"^\+91 5\d{4} \d{5}$");

    public static IReadOnlyList<string> ValidateSynthetic(FixturePack pack, ServiceAreaOptions area)
    {
        var errors = new List<string>();
        if (!pack.Synthetic) errors.Add("Pack must declare \"synthetic\": true. Only fabricated data may be imported.");
        if (string.IsNullOrWhiteSpace(pack.PackId)) errors.Add("Pack must have a packId.");
        foreach (var u in pack.Users)
        {
            var email = u.Email.Trim().ToLowerInvariant();
            if (!(email.EndsWith(".example", StringComparison.Ordinal) || email.EndsWith(".test", StringComparison.Ordinal)))
                errors.Add($"User email '{u.Email}' must use a reserved .example or .test domain.");
            if (!Roles.All.Contains(u.Role)) errors.Add($"User '{u.Email}' has unknown role '{u.Role}'.");
            if (u.Phone is not null && !FictitiousPhone.IsMatch(u.Phone))
                errors.Add($"User '{u.Email}' phone must be a fictitious '+91 5XXXX XXXXX' number.");
        }
        foreach (var c in pack.Complaints)
        {
            if (c.Lat < area.MinLatitude || c.Lat > area.MaxLatitude || c.Lng < area.MinLongitude || c.Lng > area.MaxLongitude)
                errors.Add($"Complaint '{c.Title}' is outside the service area.");
        }
        return errors;
    }

    public async Task<FixtureImportResult> ImportAsync(FixturePack pack, string userPassword, Guid? importedBy, CancellationToken ct)
    {
        var problems = ValidateSynthetic(pack, serviceArea.Value);
        if (problems.Count > 0) throw new ValidationException(new Dictionary<string, string[]> { ["pack"] = [.. problems] });
        if (string.IsNullOrWhiteSpace(userPassword)) throw ValidationException.For("password", "A password for fixture users is required.");

        var warnings = new List<string>();
        int depts = 0, wards = 0, cats = 0, users = 0, complaints = 0;

        // ---- master data
        foreach (var d in pack.Departments)
        {
            var code = d.Code.Trim().ToUpperInvariant();
            if (await db.Departments.AnyAsync(x => x.Code == code, ct)) continue;
            db.Departments.Add(new Department { Code = code, Name = d.Name.Trim() });
            depts++;
        }
        foreach (var w in pack.Wards)
        {
            var code = w.Code.Trim().ToUpperInvariant();
            if (await db.Wards.AnyAsync(x => x.Code == code, ct)) continue;
            db.Wards.Add(new Ward { Code = code, Name = w.Name.Trim(), CentroidLatitude = w.Lat, CentroidLongitude = w.Lng });
            wards++;
        }
        await db.SaveChangesAsync(ct);

        var deptByCode = await db.Departments.ToDictionaryAsync(d => d.Code, ct);
        foreach (var c in pack.Categories)
        {
            if (await db.Categories.AnyAsync(x => x.Name == c.Name, ct)) continue;
            if (!deptByCode.TryGetValue(c.Department.ToUpperInvariant(), out var dept)) { warnings.Add($"Category '{c.Name}': unknown department."); continue; }
            db.Categories.Add(new Category { Name = c.Name, DepartmentId = dept.Id, DefaultPriority = c.DefaultPriority });
            cats++;
        }
        foreach (var p in pack.Policies)
        {
            var existing = await db.ResolutionPolicies.SingleOrDefaultAsync(x => x.Priority == p.Priority, ct);
            if (existing is null) db.ResolutionPolicies.Add(new ResolutionPolicy { Priority = p.Priority, ResolutionHours = p.Hours });
        }
        await db.SaveChangesAsync(ct);

        // ---- users
        foreach (var u in pack.Users)
        {
            if (await userManager.FindByEmailAsync(u.Email) is not null) continue;
            int? deptId = null;
            if (Roles.RequiresDepartment(u.Role))
            {
                if (u.Department is null || !deptByCode.TryGetValue(u.Department.ToUpperInvariant(), out var dept))
                { warnings.Add($"User '{u.Email}': department required."); continue; }
                deptId = dept.Id;
            }
            var user = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = u.Email,
                Email = u.Email,
                EmailConfirmed = true,
                FullName = u.FullName,
                PhoneNumber = u.Phone,
                DepartmentId = deptId,
                CreatedAt = clock.GetUtcNow(),
            };
            var created = await userManager.CreateAsync(user, userPassword);
            if (!created.Succeeded) { warnings.Add($"User '{u.Email}': {string.Join(" ", created.Errors.Select(e => e.Description))}"); continue; }
            await userManager.AddToRoleAsync(user, u.Role);
            users++;
        }

        // ---- complaints, driven through the domain lifecycle
        var categories = await db.Categories.ToDictionaryAsync(c => c.Name, ct);
        var wardByCode = await db.Wards.ToDictionaryAsync(w => w.Code, ct);
        var now = clock.GetUtcNow();
        var seed = 0;

        foreach (var f in pack.Complaints)
        {
            seed++;
            var citizen = await userManager.FindByEmailAsync(f.Citizen);
            if (citizen is null || !await userManager.IsInRoleAsync(citizen, Roles.Citizen)) { warnings.Add($"'{f.Title}': unknown citizen."); continue; }
            if (!categories.TryGetValue(f.Category, out var category)) { warnings.Add($"'{f.Title}': unknown category."); continue; }
            if (!wardByCode.TryGetValue(f.Ward.ToUpperInvariant(), out var ward)) { warnings.Add($"'{f.Title}': unknown ward."); continue; }
            if (await db.Complaints.AnyAsync(c => c.CitizenId == citizen.Id && c.Title == f.Title, ct)) continue;

            var t0 = now.AddDays(-Math.Max(0, f.DaysAgo)).AddHours(-1);
            DateTimeOffset At(double hours) { var t = t0.AddHours(hours); return t < now ? t : now.AddMinutes(-1); }

            var number = await numbers.NextAsync(t0, ct);
            var complaint = Complaint.Create(number, f.Title, f.Description, category, ward.Id, f.Lat, f.Lng, f.Address,
                new Actor(citizen.Id, Roles.Citizen), t0);
            await AddPhotoAsync(complaint, null, PhotoKind.Report, citizen.Id, $"{category.Name} report", seed, t0, ct);

            try
            {
                await DriveAsync(complaint, f, category.DepartmentId, At, seed, ct);
                await RouteAndCallAsync(complaint, f, category.DepartmentId, At, ct);
            }
            catch (DomainException ex)
            {
                warnings.Add($"'{f.Title}': stopped at {complaint.Status} ({ex.Message})");
            }

            db.Complaints.Add(complaint);
            await db.SaveChangesAsync(ct);
            complaints++;
        }

        await audit.WriteAsync(AuditEvents.FixtureImported, importedBy, importedBy is null ? "System" : Roles.Administrator,
            "FixturePack", pack.PackId, new { depts, wards, cats, users, complaints }, ct);
        return new FixtureImportResult(depts, wards, cats, users, complaints, warnings);
    }

    private async Task DriveAsync(Complaint c, FixtureComplaint f, int deptId, Func<double, DateTimeOffset> at, int seed, CancellationToken ct)
    {
        var stage = f.Stage.Trim().ToLowerInvariant();
        if (stage == "submitted") return;

        var officer = await FirstInRoleAsync(Roles.Officer, deptId, null, ct)
            ?? throw new DomainException("fixture", "no officer in department");
        var officerActor = new Actor(officer.Id, Roles.Officer);

        if (stage == "rejected")
        {
            c.Reject(officerActor, "Duplicate of an existing report (synthetic fixture).", at(3));
            return;
        }

        var priority = f.Priority ?? Priority.Medium;
        c.Verify(officerActor, priority, await db.ResolutionHoursAsync(priority, ct), at(3));
        if (stage == "verified") return;

        var worker = await FirstInRoleAsync(Roles.FieldWorker, deptId, f.Worker, ct)
            ?? throw new DomainException("fixture", "no field worker in department");
        var workerActor = new Actor(worker.Id, Roles.FieldWorker);
        var a = c.Assign(worker.Id, officerActor, "Please inspect and resolve.", at(6));
        if (stage == "assigned") return;

        c.AcceptAssignment(a.Id, workerActor, at(8));
        c.StartWork(a.Id, workerActor, at(24));
        await AddPhotoAsync(c, a.Id, PhotoKind.Before, worker.Id, "Before work", seed + 100, at(24), ct);
        a.WorkLogs.Add(new WorkLog { Id = Guid.CreateVersion7(), AssignmentId = a.Id, AuthorId = worker.Id, Note = "Site inspected; materials requested.", CreatedAt = at(25) });
        if (stage == "in_progress") return;

        await AddPhotoAsync(c, a.Id, PhotoKind.After, worker.Id, "After work", seed + 200, at(48), ct);
        c.SubmitForReview(a.Id, workerActor, "Work completed.", at(48));
        if (stage == "pending_review") return;

        c.ReviewCompletion(officerActor, true, "Verified on site photos.", at(60));
        if (stage == "resolved") return;

        if (stage == "reopened")
        {
            c.Reopen(officerActor, "Issue recurred after resolution.", await db.ResolutionHoursAsync(priority, ct), at(80));
        }
    }

    /// <summary>Optional ticket routing to a handling officer (as the system administrator) and a logged call.</summary>
    private async Task RouteAndCallAsync(Complaint c, FixtureComplaint f, int deptId, Func<double, DateTimeOffset> at, CancellationToken ct)
    {
        if (f.HandlingOfficer is null) return;
        var officer = await FirstInRoleAsync(Roles.Officer, deptId, f.HandlingOfficer, ct)
            ?? throw new DomainException("fixture", "no officer in department");
        c.AssignHandlingOfficer(new Actor(Guid.Empty, Roles.Administrator), officer.Id, at(4));
        if (f.Call is { } outcome)
            c.LogCitizenCall(new Actor(officer.Id, Roles.Officer), outcome,
                "Called the citizen to confirm the exact location and access (synthetic fixture).", at(5));
    }

    private async Task AddPhotoAsync(Complaint c, Guid? assignmentId, PhotoKind kind, Guid uploader, string label, int seed, DateTimeOffset when, CancellationToken ct)
    {
        var img = await images.CreatePlaceholderAsync(label, seed, ct);
        var id = Guid.CreateVersion7();
        var key = $"complaints/{c.Id:N}/{id:N}.jpg";
        await storage.SaveAsync(key, img.Content, ct);
        c.Photos.Add(new ComplaintPhoto
        {
            Id = id, ComplaintId = c.Id, AssignmentId = assignmentId, Kind = kind, StorageKey = key,
            ContentType = img.ContentType, Width = img.Width, Height = img.Height, SizeBytes = img.Content.LongLength,
            UploadedById = uploader, UploadedAt = when,
        });
    }

    private async Task<ApplicationUser?> FirstInRoleAsync(string role, int deptId, string? preferredEmail, CancellationToken ct)
    {
        var roleId = db.Roles.Where(r => r.Name == role).Select(r => r.Id);
        var query = db.Users.Where(u => u.IsActive && u.DepartmentId == deptId && db.UserRoles.Any(ur => ur.UserId == u.Id && roleId.Contains(ur.RoleId)));
        if (preferredEmail is not null)
        {
            var normalized = preferredEmail.ToUpperInvariant();
            var preferred = await query.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
            if (preferred is not null) return preferred;
        }
        return await query.OrderBy(u => u.Email).FirstOrDefaultAsync(ct);
    }
}
