using InfraPulse.Application.Common;
using Microsoft.AspNetCore.Http;

namespace InfraPulse.Infrastructure.Identity;

/// <summary>Resolves the caller from the authenticated principal (JWT bearer in the API, cookie in the Portal).</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public bool IsAuthenticated => accessor.HttpContext?.User.Identity?.IsAuthenticated == true && UserIdOrNull is not null;

    public Guid UserId => UserIdOrNull ?? throw new UnauthorizedException();

    public string Role => accessor.HttpContext?.User.FindFirst(AppClaims.Role)?.Value ?? "";

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    private Guid? UserIdOrNull =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(AppClaims.Subject)?.Value, out var id) ? id : null;
}
