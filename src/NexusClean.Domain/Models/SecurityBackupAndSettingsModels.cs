using NexusClean.Domain.Enums;

namespace NexusClean.Domain.Models;

public sealed class BackupRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OperationId { get; set; } = string.Empty;
    public BackupType BackupType { get; set; }
    public string Description { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string BackupFilePath { get; set; } = string.Empty;
    public string Sha256Hash { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool RequiresElevation { get; set; }
    public bool IsRestored { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RestoredAt { get; set; }
    public BackupIntegrityStatus IntegrityStatus { get; set; } = BackupIntegrityStatus.Verified;
}

public sealed class RestoreRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string BackupId { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset RestoredAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ActivityHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public OperationType OperationType { get; set; }
    public string Title { get; set; } = string.Empty;
    public int ItemsAffected { get; set; }
    public int ItemsSkipped { get; set; }
    public int ErrorCount { get; set; }
    public long BytesReclaimed { get; set; }
    public bool Succeeded { get; set; } = true;
    public string Summary { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ScheduledMaintenanceTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public ScheduleFrequency Frequency { get; set; } = ScheduleFrequency.Weekly;
    public TimeSpan TimeOfDay { get; set; } = new(9, 0, 0);
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Sunday;
    public int DayOfMonth { get; set; } = 1;
    public List<CleanCategoryType> Categories { get; set; } =
    [
        CleanCategoryType.UserTemp,
        CleanCategoryType.WindowsTemp,
        CleanCategoryType.ThumbnailCache,
        CleanCategoryType.ErrorReporting
    ];
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public string LastRunStatus { get; set; } = "Never Run";
    public bool RegisteredInWindowsScheduler { get; set; }
}

public sealed class AppNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public NotificationSeverity Severity { get; set; } = NotificationSeverity.Info;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public bool IsRead { get; set; }
}

public sealed class StructuredLogEntry
{
    public DateTimeOffset Timestamp { get; set; }
    public string Level { get; set; } = "Information";
    public string Category { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Exception { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    // General
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool ConfirmDestructiveActions { get; set; } = true;
    public bool RememberWindowPosition { get; set; } = true;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1360;
    public double WindowHeight { get; set; } = 840;
    public bool WindowMaximized { get; set; }

    // Appearance
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    public string AccentColorHex { get; set; } = "#36CFFF";
    public AnimationIntensity AnimationIntensity { get; set; } = AnimationIntensity.Full;
    public LayoutDensity LayoutDensity { get; set; } = LayoutDensity.Comfortable;

    // Language
    public string LanguageCode { get; set; } = "en";

    // Cleaning
    public List<CleanCategoryType> DefaultCleanCategories { get; set; } =
    [
        CleanCategoryType.UserTemp,
        CleanCategoryType.WindowsTemp,
        CleanCategoryType.ApplicationTemp,
        CleanCategoryType.CrashDumps,
        CleanCategoryType.DiagnosticLogs,
        CleanCategoryType.ThumbnailCache,
        CleanCategoryType.ErrorReporting,
        CleanCategoryType.ChromeCache,
        CleanCategoryType.EdgeCache,
        CleanCategoryType.FirefoxCache,
        CleanCategoryType.OfficeCache,
        CleanCategoryType.AdobeCache,
        CleanCategoryType.DevToolsCache,
        CleanCategoryType.DesktopAppsCache
    ];
    public List<string> ExcludedDirectories { get; set; } = [];
    public int MinFileAgeHours { get; set; } = 24;
    public bool SkipFilesInUse { get; set; } = true;
    public bool IgnoreReparsePoints { get; set; } = true;
    public DeletionMode DefaultDeletionMode { get; set; } = DeletionMode.RecycleBin;
    public bool AutoBackupBeforeRegistryRemoval { get; set; } = true;
    public bool AutoCreateRestorePointOnUninstall { get; set; }
    public int BackupRetentionDays { get; set; } = 30;

    // Advanced
    public string UpdateChannel { get; set; } = "stable";
    public bool EnableStructuredJsonLogs { get; set; } = true;
    public bool RequestElevationOnlyOnDemand { get; set; } = true;
    public DateTimeOffset? LastUpdateCheckAt { get; set; }
}

public sealed class UpdateInfo
{
    public string CurrentVersion { get; set; } = "1.0.0";
    public string LatestVersion { get; set; } = "1.0.0";
    public bool IsUpdateAvailable { get; set; }
    public string ReleaseName { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = "https://github.com/En-Dhiaa/NEXUS-CLEAN/releases";
    public string ReleaseNotes { get; set; } = string.Empty;
    public string InstallerFileName { get; set; } = string.Empty;
    public string InstallerDownloadUrl { get; set; } = string.Empty;
    public string ChecksumAssetUrl { get; set; } = string.Empty;
    public DateTimeOffset? PublishedAt { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
}

public sealed class UpdateDownloadResult
{
    public bool Succeeded { get; set; }
    public string LocalFilePath { get; set; } = string.Empty;
    public string ComputedSha256 { get; set; } = string.Empty;
    public string ExpectedSha256 { get; set; } = string.Empty;
    public bool ChecksumVerified { get; set; }
    public bool IsAuthenticodeSigned { get; set; }
    public string SignatureSummary { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class ElevatedJobRequest
{
    public string JobId { get; set; } = Guid.NewGuid().ToString("N");
    public ElevatedActionType Action { get; set; }
    public List<string> FilePaths { get; set; } = [];
    public DeletionMode DeletionMode { get; set; } = DeletionMode.Permanent;
    public List<ElevatedRegistryTarget> RegistryTargets { get; set; } = [];
    public string? RegFileToImport { get; set; }
    public string? StartupValueName { get; set; }
    public string? StartupSubKey { get; set; }
    public bool StartupEnable { get; set; }
    public string? RestorePointDescription { get; set; }
}

public sealed class ElevatedRegistryTarget
{
    public RegistryHiveKind Hive { get; set; }
    public RegistryViewKind View { get; set; }
    public string SubKeyPath { get; set; } = string.Empty;
    public string ValueName { get; set; } = string.Empty;
}

public sealed class ElevatedJobResult
{
    public string JobId { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public bool CancelledByUser { get; set; }
    public int SucceededCount { get; set; }
    public int FailedCount { get; set; }
    public long ReclaimedBytes { get; set; }
    public List<string> Errors { get; set; } = [];
    public string Message { get; set; } = string.Empty;
}

public sealed record PathValidationResult(bool IsAllowed, string CanonicalPath, string Reason, bool RequiresElevation, bool IsReparsePoint = false)
{
    public static PathValidationResult Allow(string canonicalPath, bool requiresElevation = false)
        => new(true, canonicalPath, string.Empty, requiresElevation);

    public static PathValidationResult Block(string canonicalPath, string reason, bool isReparsePoint = false)
        => new(false, canonicalPath, reason, false, isReparsePoint);
}

public sealed record RegistryValidationResult(bool IsAllowed, string FullPath, string Reason)
{
    public static RegistryValidationResult Allow(string fullPath) => new(true, fullPath, string.Empty);
    public static RegistryValidationResult Block(string fullPath, string reason) => new(false, fullPath, reason);
}
