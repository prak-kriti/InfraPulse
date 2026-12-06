using InfraPulse.Domain.Entities;
using InfraPulse.Infrastructure;
using InfraPulse.Infrastructure.Identity;
using InfraPulse.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSerilog((services, lc) => lc
    .ReadFrom.Configuration(builder.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "InfraPulse.Portal"));

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

// Cookie authentication for the server-rendered Operations Portal (officers and administrators only).
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.LogoutPath = "/Account/Logout";
        o.AccessDeniedPath = "/Account/AccessDenied";
        o.Cookie.Name = "ip_portal";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = builder.Configuration.GetValue("Auth:SecureCookies", true)
            ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        // Unified mode (Portal served under the web app at /portal): send unauthenticated visitors to the web app,
        // which signs them in here automatically with a single-use ticket. Standalone mode keeps the local login page.
        var ssoUrl = builder.Configuration["Portal:SsoUrl"];
        if (!string.IsNullOrEmpty(ssoUrl))
        {
            o.Events.OnRedirectToLogin = ctx =>
            {
                var target = ctx.Request.PathBase + ctx.Request.Path + ctx.Request.QueryString;
                ctx.Response.Redirect($"{ssoUrl}?returnUrl={Uri.EscapeDataString(target)}");
                return Task.CompletedTask;
            };
        }
        o.Events.OnValidatePrincipal = async ctx =>
        {
            // Same revocation rule as the API: deactivation or a security-stamp change ends the session.
            var sub = ctx.Principal?.FindFirst(AppClaims.Subject)?.Value;
            var stamp = ctx.Principal?.FindFirst(AppClaims.SecurityStamp)?.Value;
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var valid = Guid.TryParse(sub, out var id) && await db.Users.AsNoTracking()
                .AnyAsync(u => u.Id == id && u.IsActive && u.SecurityStamp == stamp, ctx.HttpContext.RequestAborted);
            if (!valid)
            {
                ctx.RejectPrincipal();
                await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
// e.g. "/portal" when nginx serves the Portal inside the web app (one address for everyone).
if (builder.Configuration["Portal:PathBase"] is { Length: > 0 } pathBase) app.UsePathBase(pathBase);
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Home/Error");
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; frame-ancestors 'none'; form-action 'self'";
    await next();
});
app.UseStaticFiles();
app.UseSerilogRequestLogging();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapGet("/health", () => Results.Ok(new { status = "Healthy" })).AllowAnonymous();

await app.RunAsync();

public partial class Program;
