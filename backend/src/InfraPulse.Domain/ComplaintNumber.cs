using System.Globalization;
using System.Text.RegularExpressions;

namespace InfraPulse.Domain;

/// <summary>Human-readable complaint reference: <c>IP-{year}-{sequence:000000}</c>, e.g. IP-2026-000042.</summary>
public static partial class ComplaintNumber
{
    public static string Format(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        return string.Create(CultureInfo.InvariantCulture, $"IP-{year}-{sequence:D6}");
    }

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    [GeneratedRegex(@"^IP-\d{4}-\d{6,}$")]
    private static partial Regex Pattern();
}
