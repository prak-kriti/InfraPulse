using InfraPulse.Application;
using InfraPulse.Application.Common;
using InfraPulse.Domain.Entities;
using InfraPulse.Infrastructure.Files;
using InfraPulse.Infrastructure.Identity;
using InfraPulse.Infrastructure.Notifications;
using InfraPulse.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace InfraPulse.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Registers persistence, Identity, storage, image processing and application services.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddApplication();
        services.AddHttpContextAccessor();

        services.Configure<ServiceAreaOptions>(config.GetSection(ServiceAreaOptions.Section));
        services.Configure<UploadOptions>(config.GetSection(UploadOptions.Section));
        services.Configure<StorageOptions>(config.GetSection(StorageOptions.Section));
        services.Configure<JwtOptions>(config.GetSection(JwtOptions.Section));

        var connectionString = config.GetConnectionString("InfraPulse")
            ?? throw new InvalidOperationException("ConnectionStrings:InfraPulse is not configured.");
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(connectionString, sql =>
        {
            sql.CommandTimeout(30);
            sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery);
        }));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 10;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 4;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));

        var storageRoot = config[$"{StorageOptions.Section}:RootPath"] ?? "storage";
        services.AddDataProtection()
            .SetApplicationName("InfraPulse")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(Path.GetFullPath(storageRoot), "keys")));

        services.AddScoped<IComplaintNumberGenerator, ComplaintNumberGenerator>();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<INotificationSender, LoggingNotificationSender>();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();

        return services;
    }
}
