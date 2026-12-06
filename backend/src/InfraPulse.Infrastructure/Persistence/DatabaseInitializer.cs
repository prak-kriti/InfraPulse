using InfraPulse.Application.Common;
using InfraPulse.Application.Fixtures;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace InfraPulse.Infrastructure.Persistence;

/// <summary>
/// Startup tasks: apply migrations, ensure the four fixed roles and default resolution policies, bootstrap the
/// first administrator from configuration (no hard-coded credentials), and optionally load the synthetic demo pack.
/// </summary>
public static partial class DatabaseInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var config = sp.GetRequiredService<IConfiguration>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer));
        var db = sp.GetRequiredService<AppDbContext>();

        if (config.GetValue("Database:ApplyMigrations", true))
            await MigrateWithRetryAsync(db, logger, ct);

        await EnsureRolesAsync(sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>());
        await EnsurePoliciesAsync(db, ct);
        await BootstrapAdminAsync(sp, config, logger, ct);

        if (config.GetValue("Seed:DemoData", false))
            await SeedDemoAsync(sp, config, logger, ct);
    }

    private static async Task MigrateWithRetryAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(ct);
                LogMigrated(logger);
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
            {
                LogWaiting(logger, attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
        }
    }

    private static async Task EnsureRolesAsync(RoleManager<IdentityRole<Guid>> roles)
    {
        foreach (var role in Roles.All)
        {
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() });
        }
    }

    private static async Task EnsurePoliciesAsync(AppDbContext db, CancellationToken ct)
    {
        var existing = await db.ResolutionPolicies.Select(p => p.Priority).ToListAsync(ct);
        foreach (var p in Enum.GetValues<Priority>().Except(existing))
            db.ResolutionPolicies.Add(new ResolutionPolicy { Priority = p, ResolutionHours = DefaultHours(p) });
        await db.SaveChangesAsync(ct);
    }

    private static int DefaultHours(Priority p) => p switch
    {
        Priority.Critical => 24,
        Priority.High => 72,
        Priority.Medium => 168,
        _ => 336,
    };

    private static async Task BootstrapAdminAsync(IServiceProvider sp, IConfiguration config, ILogger logger, CancellationToken ct)
    {
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await users.GetUsersInRoleAsync(Roles.Administrator)).Count > 0) return;

        var email = config["Bootstrap:AdminEmail"];
        var password = config["Bootstrap:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            LogNoAdmin(logger);
            return;
        }

        var admin = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = config["Bootstrap:AdminName"] ?? "System Administrator",
            // The bootstrap password is single-use: it must be changed at first sign-in.
            MustChangePassword = true,
            CreatedAt = sp.GetRequiredService<TimeProvider>().GetUtcNow(),
        };
        var result = await users.CreateAsync(admin, password);
        if (!result.Succeeded)
        {
            LogAdminFailed(logger, string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }
        await users.AddToRoleAsync(admin, Roles.Administrator);
        await sp.GetRequiredService<IAuditLog>().WriteAsync(AuditEvents.AdminBootstrapped, admin.Id, "System", "User", admin.Id.ToString(), ct: ct);
        LogAdminCreated(logger);
    }

    private static async Task SeedDemoAsync(IServiceProvider sp, IConfiguration config, ILogger logger, CancellationToken ct)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        if (await db.Complaints.AnyAsync(ct)) return;

        var password = config["Seed:DemoPassword"];
        var env = sp.GetRequiredService<IHostEnvironment>();
        var relative = config["Seed:FixturePath"] ?? "fixtures/demo-pack.json";
        var path = new[] { env.ContentRootPath, AppContext.BaseDirectory }
            .Select(root => Path.Combine(root, relative))
            .FirstOrDefault(File.Exists) ?? Path.Combine(env.ContentRootPath, relative);
        if (string.IsNullOrWhiteSpace(password) || !File.Exists(path))
        {
            LogSeedSkipped(logger, path);
            return;
        }

        var pack = FixtureImporter.Parse(await File.ReadAllTextAsync(path, ct));
        var result = await sp.GetRequiredService<FixtureImporter>().ImportAsync(pack, password, null, ct);
        LogSeeded(logger, result.Users, result.Complaints, result.Warnings.Count);
        foreach (var w in result.Warnings) LogSeedWarning(logger, w);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database migrations applied.")]
    private static partial void LogMigrated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database not ready (attempt {Attempt}): {Reason}")]
    private static partial void LogWaiting(ILogger logger, int attempt, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No administrator exists and Bootstrap:AdminEmail/AdminPassword are not configured.")]
    private static partial void LogNoAdmin(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Bootstrap administrator could not be created: {Errors}")]
    private static partial void LogAdminFailed(ILogger logger, string errors);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bootstrap administrator created; password change is required at first sign-in.")]
    private static partial void LogAdminCreated(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Demo seed skipped: Seed:DemoPassword not set or fixture file missing ({Path}).")]
    private static partial void LogSeedSkipped(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Synthetic demo pack loaded: {Users} users, {Complaints} complaints, {Warnings} warnings.")]
    private static partial void LogSeeded(ILogger logger, int users, int complaints, int warnings);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fixture warning: {Warning}")]
    private static partial void LogSeedWarning(ILogger logger, string warning);
}
