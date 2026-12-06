using System.Net.Mail;

namespace InfraPulse.Application.Common;

/// <summary>Small fluent validator: collect field errors, then <see cref="ThrowIfInvalid"/>.</summary>
public sealed class Validator
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.OrdinalIgnoreCase);

    public bool IsValid => _errors.Count == 0;

    public Validator Required(string field, string? value, int maxLength = int.MaxValue, int minLength = 1)
    {
        if (string.IsNullOrWhiteSpace(value)) return Add(field, "This field is required.");
        var len = value.Trim().Length;
        if (len < minLength) Add(field, $"Must be at least {minLength} characters.");
        if (len > maxLength) Add(field, $"Must be at most {maxLength} characters.");
        return this;
    }

    public Validator Optional(string field, string? value, int maxLength)
    {
        if (value is not null && value.Trim().Length > maxLength) Add(field, $"Must be at most {maxLength} characters.");
        return this;
    }

    public Validator Email(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Add(field, "This field is required.");
        if (value.Length > 256 || !MailAddress.TryCreate(value, out var parsed) || parsed.Address != value.Trim())
            Add(field, "Must be a valid email address.");
        return this;
    }

    public Validator Range(string field, double value, double min, double max)
    {
        if (double.IsNaN(value) || value < min || value > max) Add(field, $"Must be between {min} and {max}.");
        return this;
    }

    public Validator Must(bool condition, string field, string error) => condition ? this : Add(field, error);

    public Validator Add(string field, string error)
    {
        if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = [];
        list.Add(error);
        return this;
    }

    public void ThrowIfInvalid()
    {
        if (!IsValid) throw new ValidationException(_errors.ToDictionary(k => k.Key, v => v.Value.ToArray()));
    }
}
