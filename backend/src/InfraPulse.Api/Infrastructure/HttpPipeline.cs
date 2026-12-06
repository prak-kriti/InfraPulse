using InfraPulse.Application.Common;
using InfraPulse.Infrastructure.Identity;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Api.Infrastructure;

/// <summary>Maps expected application errors to RFC 7807 problem responses; unexpected errors become a generic 500.</summary>
public sealed partial class AppExceptionHandler(IProblemDetailsService problemDetails, ILogger<AppExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var http = httpContext;
        var (status, title, code) = exception switch
        {
            ValidationException v => (StatusCodes.Status400BadRequest, v.Message, v.Code),
            NotFoundException n => (StatusCodes.Status404NotFound, n.Message, n.Code),
            ForbiddenException f => (StatusCodes.Status403Forbidden, f.Message, f.Code),
            UnauthorizedException u => (StatusCodes.Status401Unauthorized, u.Message, u.Code),
            ConflictException c => (StatusCodes.Status409Conflict, c.Message, c.Code),
            BadHttpRequestException b => (b.StatusCode, "The request was invalid.", "bad_request"),
            OperationCanceledException when http.RequestAborted.IsCancellationRequested => (499, "Request cancelled.", "cancelled"),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred.", "server_error"),
        };

        if (status == StatusCodes.Status500InternalServerError) LogUnhandled(logger, exception);

        var problem = new ProblemDetails { Status = status, Title = title, Type = $"https://infrapulse.example/problems/{code}" };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = http.TraceIdentifier;
        if (exception is ValidationException ve) problem.Extensions["errors"] = ve.Errors;

        http.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem, Exception = exception });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception")]
    private static partial void LogUnhandled(ILogger logger, Exception ex);
}

public static class PipelineExtensions
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h.XContentTypeOptions = "nosniff";
        h.XFrameOptions = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "geolocation=(), camera=(), microphone=()";
        if (!ctx.Request.Path.StartsWithSegments("/swagger"))
            h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
        await next();
    });

    private static readonly string[] AllowedWhilePasswordChangeRequired =
        ["/api/auth/change-password", "/api/auth/me", "/api/auth/logout", "/api/auth/refresh"];

    /// <summary>Accounts flagged MustChangePassword (bootstrap admin, admin resets) can do nothing else until they change it.</summary>
    public static IApplicationBuilder UseMustChangePasswordGate(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.User.Identity?.IsAuthenticated == true
            && ctx.User.FindFirst(AppClaims.MustChangePassword)?.Value == "true"
            && !AllowedWhilePasswordChangeRequired.Any(p => ctx.Request.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = 403,
                Title = "You must change your password before continuing.",
                Extensions = { ["code"] = "password_change_required" },
            }, options: null, contentType: "application/problem+json");
            return;
        }
        await next();
    });
}
