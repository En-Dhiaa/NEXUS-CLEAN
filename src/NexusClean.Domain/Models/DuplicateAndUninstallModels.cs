using NexusClean.Domain.Enums;

namespace NexusClean.Domain.Models;

public sealed class DuplicateScanOptions
{
    public List<string> TargetPaths { get; set; } = [];
    public List<string> IncludedExtensions { get; set; } = [];
    public long MinFileSizeBytes { get; set; } = 1024;
    public long? MaxFileSizeBytes { get; set; }
    public DateTimeOffset? ModifiedAfterUtc { get; set; }
    public DateTimeOffset? ModifiedBeforeUtc { get; set; }
    public bool ExcludeSystemDirectories { get; set; } = true;
    public bool ExcludeApplicationDirectories { get; set; } = true;
    public bool IgnoreReparsePoints { get; set; } = true;
    public List<string> ExcludedPaths { get; set; } = [];
}

public sealed class DuplicateFileEntry
{
    public string GroupId { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public DateTimeOffset ModifiedUtc { get; set; }
    public string Sha256Hash { get; set; } = string.Empty;
    public string FileIdentity { get; set; } = string.Empty;
    public bool IsOriginal { get; set; }
    public bool IsSelected { get; set; }
    public bool IsImage { get; set; }
}

public sealed class DuplicateGroup
{
    public string GroupId { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Sha256Hash { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public List<DuplicateFileEntry> Files { get; set; } = [];
    public long WastedBytes => Files.Count > 1 ? FileSizeBytes * (Files.Count - 1) : 0;
}

public sealed class DuplicateScanResult
{
    public List<DuplicateGroup> Groups { get; set; } = [];
    public int TotalFilesScanned { get; set; }
    public int TotalDuplicateFiles => Groups.Sum(g => Math.Max(0, g.Files.Count - 1));
    public long TotalWastedBytes => Groups.Sum(g => g.WastedBytes);
    public int HardLinksSkipped { get; set; }
    public int ReparsePointsSkipped { get; set; }
    public int AccessErrors { get; set; }
    public bool WasCancelled { get; set; }
    public TimeSpan Elapsed { get; set; }
}

public sealed class InstalledApplication
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string InstallDate { get; set; } = string.Empty;
    public string InstallLocation { get; set; } = string.Empty;
    public long EstimatedSizeBytes { get; set; }
    public string UninstallString { get; set; } = string.Empty;
    public string QuietUninstallString { get; set; } = string.Empty;
    public AppInstallSource InstallSource { get; set; }
    public RegistryHiveKind? RegistryHive { get; set; }
    public RegistryViewKind? RegistryView { get; set; }
    public string RegistryKeyPath { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public string DisplayIcon { get; set; } = string.Empty;
    public string PackageFullName { get; set; } = string.Empty;
    public bool IsSystemComponent { get; set; }
    public bool IsMsi => !string.IsNullOrWhiteSpace(ProductCode);
}

public sealed class LeftoverFileItem
{
    public string Path { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool IsDirectory { get; set; }
    public bool RequiresElevation { get; set; }
    public LeftoverConfidence Confidence { get; set; } = LeftoverConfidence.High;
    public bool IsSelected { get; set; } = true;
}

public sealed class LeftoverRegistryItem
{
    public RegistryHiveKind RootHive { get; set; }
    public RegistryViewKind RegistryView { get; set; }
    public string SubKeyPath { get; set; } = string.Empty;
    public string ValueName { get; set; } = string.Empty;
    public string FullPath => $"{(RootHive == RegistryHiveKind.Hklm ? "HKLM" : "HKCU")}\\{SubKeyPath}" +
                              (string.IsNullOrEmpty(ValueName) ? string.Empty : $"\\{ValueName}");
    public string Reason { get; set; } = string.Empty;
    public LeftoverConfidence Confidence { get; set; } = LeftoverConfidence.High;
    public bool RequiresElevation => RootHive == RegistryHiveKind.Hklm;
    public bool IsSelected { get; set; } = true;
}

public sealed class UninstallSession
{
    public string SessionId { get; set; } = Guid.NewGuid().ToString("N");
    public InstalledApplication TargetApp { get; set; } = new();
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? RegistryBackupId { get; set; }
    public bool RestorePointAttempted { get; set; }
    public bool RestorePointCreated { get; set; }
    public int? UninstallerExitCode { get; set; }
    public bool IsForced { get; set; }
    public List<LeftoverFileItem> LeftoverFiles { get; set; } = [];
    public List<LeftoverRegistryItem> LeftoverRegistryKeys { get; set; } = [];
}

public sealed class UninstallReport
{
    public string SessionId { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public DateTimeOffset CompletedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool UninstallerRan { get; set; }
    public int? UninstallerExitCode { get; set; }
    public int FilesRemoved { get; set; }
    public int RegistryItemsRemoved { get; set; }
    public long ReclaimedBytes { get; set; }
    public int ErrorCount { get; set; }
    public List<string> BackupIds { get; set; } = [];
    public List<string> Messages { get; set; } = [];
}
