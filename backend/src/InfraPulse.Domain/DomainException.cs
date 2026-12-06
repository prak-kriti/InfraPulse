namespace InfraPulse.Domain;

/// <summary>
/// Raised when a business rule or lifecycle transition is violated.
/// Mapped to HTTP 409 Conflict by the API (the request is well-formed but not allowed in the current state).
/// </summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
