using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using InfraPulse.Api.Infrastructure;
using InfraPulse.Infrastructure;
using InfraPulse.Infrastructure.Identity;
using InfraPulse.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- logging (Serilog)
builder.Services.AddSerilog((services, lc) => lc
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "InfraPulse.Api"));

// ---------------------------------------------------------------- application + infrastructure
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddOpenApi();

// ---------------------------------------------------------------- authentication (JWT bearer)
var jwt = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = jwt.GetKey(),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = AppClaims.Name,
            RoleClaimType = AppClaims.Role,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        };
        o.Events = new JwtBearerEvents
        {
            // Immediate revocation: a token is rejected once the user is deactivated or their security stamp
            // changes (password change/reset, role change), even before the token expires.
            OnTokenValidated = async ctx =>
            {
                var sub = ctx.Principal?.FindFirst(AppClaims.Subject)?.Value;
                var stamp = ctx.Principal?.FindFirst(AppClaims.SecurityStamp)?.Value;
                if (!Guid.TryParse(sub, out var userId)) { ctx.Fail("Invalid subject."); return; }
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.SecurityStamp }).SingleOrDefaultAsync(ctx.HttpContext.RequestAborted);
                if (user is null || !user.IsActive || user.SecurityStamp != stamp) ctx.Fail("Token revoked.");
            },
        };
    });
builder.Services.AddAuthorization();

// ---------------------------------------------------------------- rate limiting (credential endpoints)
var authPermits = builder.Configuration.GetValue("RateLimiting:AuthPermitPerMinute", 20);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // Behind the bundled nginx reverse proxy (container network). Restrict KnownProxies for real deployments.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 8 * 1024 * 1024);

var app = builder.Build();

// ---------------------------------------------------------------- pipeline
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSecurityHeaders();
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "InfraPulse API v1"));
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseMustChangePasswordGate();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
        await db.Database.CanConnectAsync(ct) ? Results.Ok(new { status = "Healthy" }) : Results.StatusCode(503))
    .AllowAnonymous();

if (!app.Configuration.GetValue("Database:SkipInitialization", false))
    await DatabaseInitializer.InitializeAsync(app.Services);

await app.RunAsync();

public partial class Program;
