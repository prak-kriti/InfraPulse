namespace InfraPulse.Application.Common;

/// <summary>Base type for expected, client-facing errors. Hosts translate these to HTTP problem responses.</summary>
public abstract class AppException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>404. Also used when a caller is not allowed to know an object exists (object-level authorization).</summary>
public sealed class NotFoundException(string message = "The requested resource was not found.")
    : AppException("not_found", message);

/// <summary>403 for role/permission failures where existence is not secret.</summary>
public sealed class ForbiddenException(string message = "You are not allowed to perform this action.")
    : AppException("forbidden", message);

/// <summary>409 for concurrency conflicts and duplicate actions.</summary>
public sealed class ConflictException(string message, string code = "conflict")
    : AppException(code, message);

/// <summary>401 for authentication failures (bad credentials, invalid refresh token).</summary>
public sealed class UnauthorizedException(string message = "Authentication failed.", string code = "unauthorized")
    : AppException(code, message);

/// <summary>400 with per-field errors.</summary>
public sealed class ValidationException(IReadOnlyDictionary<string, string[]> errors)
    : AppException("validation_failed", "One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public static ValidationException For(string field, string error) => new(new Dictionary<string, string[]> { [field] = [error] });
}
