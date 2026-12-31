using NexusClean.Domain.Enums;

namespace NexusClean.Domain.Models;

public sealed class DriveTelemetry
{
    public string Name { get; set; } = string.Empty;
    public string VolumeLabel { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public long FreeBytes { get; set; }
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? Math.Round(UsedBytes * 100.0 / TotalBytes, 1) : 0;
    public bool IsSystemDrive { get; set; }
}

public sealed class StorageHealthInfo
{
    public string DeviceName { get; set; } = string.Empty;
    public string MediaType { get; set; } = "Unknown";
    public string HealthStatus { get; set; } = "Unavailable";
    public string OperationalStatus { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public bool IsAvailable { get; set; }
}

public sealed class HealthScoreFactor
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public int Score { get; set; }
    public int MaxScore { get; set; }
    public string Detail { get; set; } = string.Empty;
}

public sealed class HealthScoreReport
{
    public int TotalScore { get; set; }
    public string GradeKey { get; set; } = "Good";
    public List<HealthScoreFactor> Factors { get; set; } = [];
    public string MethodologyNote { get; set; } =
        "Calculated transparently from measurable disk free space, detected junk, startup count, RAM load, and maintenance recency.";
}

public sealed class SystemSnapshot
{
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.UtcNow;
    public string WindowsCaption { get; set; } = string.Empty;
    public string WindowsVersion { get; set; } = string.Empty;
    public string WindowsBuild { get; set; } = string.Empty;
    public string Architecture { get; set; } = "x64";
    public string MachineName { get; set; } = Environment.MachineName;
    public bool IsElevated { get; set; }
    public double CpuUsagePercent { get; set; }
    public long TotalMemoryBytes { get; set; }
    public long UsedMemoryBytes { get; set; }
    public double MemoryUsagePercent => TotalMemoryBytes > 0 ? Math.Round(UsedMemoryBytes * 100.0 / TotalMemoryBytes, 1) : 0;
    public long TotalDiskBytes { get; set; }
    public long UsedDiskBytes { get; set; }
    public long FreeDiskBytes { get; set; }
    public List<DriveTelemetry> Drives { get; set; } = [];
    public List<StorageHealthInfo> DriveHealth { get; set; } = [];
    public HealthScoreReport HealthScore { get; set; } = new();
    public DateTimeOffset? LastScanAt { get; set; }
    public DateTimeOffset? LastCleanAt { get; set; }
    public long DetectedJunkBytes { get; set; }
    public long DuplicateFilesBytes { get; set; }
    public int InstalledAppsCount { get; set; }
    public int StartupAppsCount { get; set; }
}
