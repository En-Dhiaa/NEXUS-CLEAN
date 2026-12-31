using NexusClean.Domain.Enums;

namespace NexusClean.Domain.Models;

public sealed class ScanItem
{
    public string Path { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset LastModifiedUtc { get; set; }
    public CleanCategoryType Category { get; set; }
    public bool RequiresElevation { get; set; }
    public bool IsDirectory { get; set; }
    public bool IsSpecialRecycleBin { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class CleanCategoryResult
{
    public CleanCategoryType Category { get; set; }
    public string TitleKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string DescriptionKey { get; set; } = string.Empty;
    public string GroupKey { get; set; } = "Windows";
    public RiskLevel Risk { get; set; } = RiskLevel.Safe;
    public bool RequiresElevation { get; set; }
    public bool IsSelected { get; set; } = true;
    public bool IsOptInSensitive { get; set; }
    public string WarningKey { get; set; } = string.Empty;
    public List<ScanItem> Items { get; set; } = [];
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string StatusNote { get; set; } = string.Empty;
}

public sealed class ScanProgress
{
    public string CurrentCategory { get; set; } = string.Empty;
    public string CurrentPath { get; set; } = string.Empty;
    public int ItemsScanned { get; set; }
    public long BytesDetected { get; set; }
    public double PercentComplete { get; set; }
    public bool IsIndeterminate { get; set; }
    public string Stage { get; set; } = string.Empty;
}

public sealed class CleanItemError
{
    public string Path { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public bool WasLocked { get; set; }
    public bool WasAccessDenied { get; set; }
}

public sealed class CleanExecutionResult
{
    public string OperationId { get; set; } = Guid.NewGuid().ToString("N");
    public OperationType OperationType { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.UtcNow;
    public int DeletedCount { get; set; }
    public int SkippedCount { get; set; }
    public int ErrorCount { get; set; }
    public long ReclaimedBytes { get; set; }
    public bool WasCancelled { get; set; }
    public List<CleanItemError> Errors { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public string Summary { get; set; } = string.Empty;
}
