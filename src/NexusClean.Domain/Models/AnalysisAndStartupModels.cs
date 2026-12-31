using NexusClean.Domain.Enums;

namespace NexusClean.Domain.Models;

public sealed class DropZoneItem
{
    public string Path { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ItemType { get; set; } = "File";
    public string ResolvedShortcutTarget { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IsDirectory { get; set; }
    public bool IsProtected { get; set; }
    public bool IsReparsePoint { get; set; }
    public bool RequiresElevation { get; set; }
    public string ProtectionReason { get; set; } = string.Empty;
    public bool IsSelected { get; set; } = true;
}

public sealed class DropZoneResult
{
    public DeletionMode Mode { get; set; }
    public int DeletedCount { get; set; }
    public int SkippedProtectedCount { get; set; }
    public int ErrorCount { get; set; }
    public long ReclaimedBytes { get; set; }
    public List<CleanItemError> Errors { get; set; } = [];
    public List<string> Details { get; set; } = [];
}

public sealed class DiskNode
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public bool IsDirectory { get; set; }
    public string Extension { get; set; } = string.Empty;
    public DateTimeOffset LastModifiedUtc { get; set; }
    public List<DiskNode> Children { get; set; } = [];
    public double PercentageOfParent { get; set; }
}

public sealed class ExtensionStat
{
    public string Extension { get; set; } = string.Empty;
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public double Percentage { get; set; }
}

public sealed class DiskAnalysisResult
{
    public string RootPath { get; set; } = string.Empty;
    public DiskNode RootNode { get; set; } = new();
    public List<DiskNode> LargestFolders { get; set; } = [];
    public List<DiskNode> LargestFiles { get; set; } = [];
    public List<ExtensionStat> Extensions { get; set; } = [];
    public long TotalAnalyzedBytes { get; set; }
    public int TotalFiles { get; set; }
    public int TotalFolders { get; set; }
    public int AccessErrors { get; set; }
    public bool WasCancelled { get; set; }
    public TimeSpan Elapsed { get; set; }
}

public sealed class LargeFileItem
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset LastModifiedUtc { get; set; }
    public bool IsSelected { get; set; }
}

public sealed class EmptyFolderItem
{
    public string FullPath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ParentPath { get; set; } = string.Empty;
    public DateTimeOffset LastModifiedUtc { get; set; }
    public int Depth { get; set; }
    public bool IsSelected { get; set; } = true;
}

public sealed class StartupItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public StartupLocationType Location { get; set; }
    public string LocationDisplay { get; set; } = string.Empty;
    public string RegistrySubKey { get; set; } = string.Empty;
    public string RegistryValueName { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public bool IsProtectedSystem { get; set; }
    public string ProtectionReason { get; set; } = string.Empty;
    public SignatureStatus SignatureStatus { get; set; } = SignatureStatus.Unknown;
    public string SignatureIssuer { get; set; } = string.Empty;
    public string ImpactEstimate { get; set; } = "Not Measured";
    public bool RequiresElevation { get; set; }
}
