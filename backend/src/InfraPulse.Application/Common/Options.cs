namespace InfraPulse.Application.Common;

/// <summary>Geographic bounding box of the service area (Lucknow). Complaint coordinates outside it are rejected.</summary>
public sealed class ServiceAreaOptions
{
    public const string Section = "ServiceArea";
    public double MinLatitude { get; set; } = 26.70;
    public double MaxLatitude { get; set; } = 27.05;
    public double MinLongitude { get; set; } = 80.75;
    public double MaxLongitude { get; set; } = 81.15;
    public double CenterLatitude { get; set; } = 26.8467;
    public double CenterLongitude { get; set; } = 80.9462;

    /// <summary>Decimal places used for coordinates shown on the public (citizen) map (3 ≈ 110 m).</summary>
    public int PublicMapPrecision { get; set; } = 3;
}

public sealed class UploadOptions
{
    public const string Section = "Uploads";
    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;
    public int MaxPixelCount { get; set; } = 40_000_000;
    public int MaxDimension { get; set; } = 10_000;
    public int OutputMaxEdge { get; set; } = 1920;
    public int JpegQuality { get; set; } = 82;
    public int MaxPhotosPerKind { get; set; } = 5;
}
