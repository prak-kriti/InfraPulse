using System.Globalization;
using System.Text.RegularExpressions;
using InfraPulse.Domain;

namespace InfraPulse.Portal;

/// <summary>Presentation helpers shared by the Razor views.</summary>
public static partial class Display
{
    public static string Label(Enum value) => SplitWords().Replace(value.ToString(), " $1");

    public static string StatusClass(ComplaintStatus s) => s switch
    {
        ComplaintStatus.Submitted => "b-new",
        ComplaintStatus.Verified or ComplaintStatus.Reopened => "b-warn",
        ComplaintStatus.Assigned or ComplaintStatus.InProgress => "b-info",
        ComplaintStatus.PendingReview => "b-review",
        ComplaintStatus.Resolved => "b-ok",
        _ => "b-muted",
    };

    public static string PriorityClass(Priority? p) => p switch
    {
        Priority.Critical => "b-danger",
        Priority.High => "b-warn",
        Priority.Medium => "b-info",
        Priority.Low => "b-muted",
        _ => "b-muted",
    };

    public static string Date(DateTimeOffset? d) =>
        d is { } v ? v.ToUniversalTime().ToString("dd MMM yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture) : "—";

    /// <summary>Plain dialable number for a tel: link (keeps the leading + and digits only).</summary>
    public static string TelHref(string phone) => string.Concat(phone.Where(ch => ch == '+' || char.IsAsciiDigit(ch)));

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex SplitWords();
}
