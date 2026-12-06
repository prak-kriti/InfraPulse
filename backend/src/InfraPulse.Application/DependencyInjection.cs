using InfraPulse.Application.Common;
using InfraPulse.Application.Fixtures;
using InfraPulse.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InfraPulse.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<AuthService>();
        services.AddScoped<LookupService>();
        services.AddScoped<ComplaintService>();
        services.AddScoped<PhotoService>();
        services.AddScoped<OfficerService>();
        services.AddScoped<WorkerService>();
        services.AddScoped<InsightsService>();
        services.AddScoped<AdminService>();
        services.AddScoped<FixtureImporter>();
        return services;
    }
}
