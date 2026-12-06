using InfraPulse.Domain;

namespace InfraPulse.Application.Fixtures;

/// <summary>
/// Synthetic fixture pack format. All data must be fabricated: user emails must use the reserved
/// <c>.example</c> / <c>.test</c> TLDs (RFC 2606) so no real person can be addressed.
/// </summary>
public sealed class FixturePack
{
    public string PackId { get; set; } = "";
    public bool Synthetic { get; set; }
    public List<FixtureDepartment> Departments { get; set; } = [];
    public List<FixtureWard> Wards { get; set; } = [];
    public List<FixtureCategory> Categories { get; set; } = [];
    public List<FixturePolicy> Policies { get; set; } = [];
    public List<FixtureUser> Users { get; set; } = [];
    public List<FixtureComplaint> Complaints { get; set; } = [];
}

public sealed record FixtureDepartment(string Code, string Name);
public sealed record FixtureWard(string Code, string Name, double Lat, double Lng);
public sealed record FixtureCategory(string Name, string Department, Priority DefaultPriority);
public sealed record FixturePolicy(Priority Priority, int Hours);
/// <param name="Phone">Optional fictitious phone number (see <see cref="FixtureImporter.FictitiousPhone"/>).</param>
public sealed record FixtureUser(string FullName, string Email, string Role, string? Department, string? Phone = null);

/// <summary>
/// A complaint and the lifecycle stage it should be driven to through the real domain model:
/// submitted | verified | rejected | assigned | in_progress | pending_review | resolved | reopened.
/// </summary>
public sealed record FixtureComplaint(
    string Citizen, string Title, string Description, string Category, string Ward,
    double Lat, double Lng, string? Address, int DaysAgo, string Stage, Priority? Priority, string? Worker,
    string? HandlingOfficer = null, CallOutcome? Call = null);
