namespace InfraPulse.Domain.Entities;

public class Department
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Ward
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public double CentroidLatitude { get; set; }
    public double CentroidLongitude { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Category
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int DepartmentId { get; set; }
    public Department? Department { get; set; }
    public Priority DefaultPriority { get; set; } = Priority.Medium;
    public bool IsActive { get; set; } = true;
}

/// <summary>Resolution deadline (SLA) per priority, configurable by the administrator.</summary>
public class ResolutionPolicy
{
    public int Id { get; set; }
    public Priority Priority { get; set; }
    public int ResolutionHours { get; set; }

    public DateTimeOffset DueFrom(DateTimeOffset start) => start.AddHours(ResolutionHours);
}
