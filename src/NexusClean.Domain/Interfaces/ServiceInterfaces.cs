using NexusClean.Domain.Enums;
using NexusClean.Domain.Models;

namespace NexusClean.Domain.Interfaces;

public interface ISafetyPathValidator
{
    PathValidationResult ValidateJunkDeletion(string path, IEnumerable<string>? userExclusions = null);
    PathValidationResult ValidateExplicitDeletion(string path, IEnumerable<string>? userExclusions = null);
    bool IsProtectedDirectory(string path, out string reason);
    bool IsReparsePoint(string path);
    bool RequiresElevation(string path);
    bool IsExcludedByUser(string path, IEnumerable<string>? userExclusions);
    string NormalizePath(string path);
}

public interface IRegistrySafetyValidator
{
    RegistryValidationResult ValidateForDeletion(RegistryHiveKind hive, RegistryViewKind view, string subKeyPath, string? valueName = null);
    RegistryValidationResult ValidateForBackupExport(RegistryHiveKind hive, string subKeyPath);
}

public interface ISystemTelemetryService
{
    Task<SystemSnapshot> CaptureSnapshotAsync(CancellationToken ct = default);
    Task<double> SampleCpuUsagePercentAsync(CancellationToken ct = default);
    Task<List<StorageHealthInfo>> QueryStorageHealthAsync(CancellationToken ct = default);
    List<DriveTelemetry> GetDrives();
    bool IsProcessElevated();
}

public interface IShellOperationsService
{
    (long Bytes, long ItemCount) QueryRecycleBin();
    bool EmptyRecycleBin(bool showConfirmation = false);
    bool MoveToRecycleBin(string path, out string error);
    bool DeletePermanently(string path, bool isDirectory, out string error);
    bool SecureEraseFile(string path, int passes, out string error);
    void RevealInExplorer(string path);
    void ShowFileProperties(string path);
    string? ResolveShortcutTarget(string lnkPath);
    string GetFileIdentity(string path);
    bool IsFileInUse(string path);
}

public interface IWindowsRegistryService
{
    Task<bool> ExportKeyAsync(RegistryHiveKind hive, RegistryViewKind view, string subKeyPath, string outputRegFile, CancellationToken ct = default);
    Task<bool> ImportRegFileAsync(string regFilePath, CancellationToken ct = default);
    bool DeleteKeyOrValue(RegistryHiveKind hive, RegistryViewKind view, string subKeyPath, string valueName, out string error);
    bool KeyExists(RegistryHiveKind hive, RegistryViewKind view, string subKeyPath);
    List<string> EnumerateSubKeys(RegistryHiveKind hive, RegistryViewKind view, string parentSubKey);
    List<string> EnumerateValueNames(RegistryHiveKind hive, RegistryViewKind view, string subKey);
    object? GetValue(RegistryHiveKind hive, RegistryViewKind view, string subKey, string valueName);
    bool SetStartupApproved(StartupLocationType location, string valueName, bool enabled, out string error);
    bool? GetStartupApproved(StartupLocationType location, string valueName);
}

public interface IElevationService
{
    bool IsCurrentProcessElevated { get; }
    bool IsHelperAvailable { get; }
    Task<ElevatedJobResult> ExecuteElevatedJobAsync(ElevatedJobRequest request, CancellationToken ct = default);
}

public interface IInstalledAppsService
{
    Task<List<InstalledApplication>> GetInstalledApplicationsAsync(bool includeSystemComponents = false, CancellationToken ct = default);
}

public interface IStartupManagerService
{
    Task<List<StartupItem>> GetStartupItemsAsync(CancellationToken ct = default);
    Task<(bool Succeeded, string Message)> SetStartupEnabledAsync(StartupItem item, bool enabled, CancellationToken ct = default);
    SignatureStatus VerifyDigitalSignature(string filePath, out string issuer);
}

public interface ISmartCleanService
{
    Task<List<CleanCategoryResult>> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    Task<CleanExecutionResult> CleanAsync(
        IEnumerable<CleanCategoryResult> selectedCategories,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    void Pause();
    void Resume();
    bool IsPaused { get; }
}

public interface IDeepCleanService
{
    Task<List<CleanCategoryResult>> ScanAsync(
        IEnumerable<string>? extraFolders = null,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    Task<CleanExecutionResult> CleanAsync(
        IEnumerable<CleanCategoryResult> selectedCategories,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
}

public interface IPrivacyCleanerService
{
    Task<List<CleanCategoryResult>> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    Task<CleanExecutionResult> CleanAsync(
        IEnumerable<CleanCategoryResult> selectedCategories,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    List<string> GetRunningBrowsers();
}

public interface IDuplicateFinderService
{
    Task<DuplicateScanResult> ScanAsync(
        DuplicateScanOptions options,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    Task<CleanExecutionResult> DeleteSelectedAsync(
        IEnumerable<DuplicateGroup> groups,
        DeletionMode mode,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    void SelectAllExceptOriginal(IEnumerable<DuplicateGroup> groups);
    void SmartSelect(IEnumerable<DuplicateGroup> groups);
    void SelectByFolder(IEnumerable<DuplicateGroup> groups, string folderPath);
    void SelectByExtension(IEnumerable<DuplicateGroup> groups, string extension);
    void Pause();
    void Resume();
    bool IsPaused { get; }
}

public interface IDeepUninstallerService
{
    Task<UninstallSession> StartStandardUninstallAsync(
        InstalledApplication app,
        bool createRestorePoint,
        IProgress<string>? status = null,
        CancellationToken ct = default);
    Task<UninstallSession> StartForcedUninstallScanAsync(
        string targetPathOrAppName,
        InstalledApplication? knownApp = null,
        IProgress<string>? status = null,
        CancellationToken ct = default);
    Task<UninstallReport> CleanLeftoversAsync(
        UninstallSession session,
        IEnumerable<LeftoverFileItem> selectedFiles,
        IEnumerable<LeftoverRegistryItem> selectedRegistryItems,
        DeletionMode fileDeletionMode,
        CancellationToken ct = default);
}

public interface IDropZoneService
{
    Task<List<DropZoneItem>> InspectPathsAsync(IEnumerable<string> paths, CancellationToken ct = default);
    Task<DropZoneResult> ExecuteDeletionAsync(
        IEnumerable<DropZoneItem> items,
        DeletionMode mode,
        int secureErasePasses = 1,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
}

public interface IDiskAnalyzerService
{
    Task<DiskAnalysisResult> AnalyzeAsync(
        string rootPath,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
}

public interface ILargeFilesService
{
    Task<List<LargeFileItem>> ScanAsync(
        IEnumerable<string> rootPaths,
        long minSizeBytes,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    Task<CleanExecutionResult> DeleteAsync(
        IEnumerable<LargeFileItem> items,
        DeletionMode mode,
        CancellationToken ct = default);
}

public interface IEmptyFoldersService
{
    Task<List<EmptyFolderItem>> ScanAsync(
        IEnumerable<string> rootPaths,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default);
    Task<CleanExecutionResult> DeleteAsync(
        IEnumerable<EmptyFolderItem> items,
        CancellationToken ct = default);
}

public interface IBackupService
{
    string BackupRootDirectory { get; }
    Task<BackupRecord?> BackupRegistryKeyAsync(
        string operationId,
        string description,
        RegistryHiveKind hive,
        RegistryViewKind view,
        string subKeyPath,
        CancellationToken ct = default);
    Task<BackupRecord?> BackupFileAsync(
        string operationId,
        string description,
        string filePath,
        CancellationToken ct = default);
    Task<BackupRecord?> RecordExternalRestorePointAsync(string operationId, string description);
    Task<BackupIntegrityStatus> VerifyIntegrityAsync(string backupId, CancellationToken ct = default);
    Task<RestoreRecord> RestoreAsync(string backupId, CancellationToken ct = default);
    Task<List<BackupRecord>> GetBackupsAsync(CancellationToken ct = default);
    Task<List<RestoreRecord>> GetRestoresAsync(CancellationToken ct = default);
    Task<int> PruneExpiredBackupsAsync(int retentionDays, CancellationToken ct = default);
    Task<bool> DeleteBackupAsync(string backupId, CancellationToken ct = default);
}

public interface IScheduledMaintenanceService
{
    Task<List<ScheduledMaintenanceTask>> GetSchedulesAsync(CancellationToken ct = default);
    Task SaveScheduleAsync(ScheduledMaintenanceTask task, CancellationToken ct = default);
    Task DeleteScheduleAsync(string taskId, CancellationToken ct = default);
    Task<CleanExecutionResult> RunNowAsync(string taskId, IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
}

public interface IReportExportService
{
    Task ExportHistoryPdfAsync(string filePath, IEnumerable<ActivityHistoryEntry> entries, string reportTitle, CancellationToken ct = default);
    Task ExportHistoryCsvAsync(string filePath, IEnumerable<ActivityHistoryEntry> entries, CancellationToken ct = default);
    Task ExportDiskAnalysisCsvAsync(string filePath, DiskAnalysisResult analysis, CancellationToken ct = default);
    Task ExportDiskAnalysisPdfAsync(string filePath, DiskAnalysisResult analysis, CancellationToken ct = default);
}

public interface IUpdateService
{
    string CurrentVersion { get; }
    Task<UpdateInfo> CheckForUpdatesAsync(CancellationToken ct = default);
    Task<UpdateDownloadResult> DownloadAndVerifyUpdateAsync(
        UpdateInfo updateInfo,
        IProgress<double>? progress = null,
        CancellationToken ct = default);
}

public interface ISettingsStore
{
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;
    Task<AppSettings> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
    string SettingsFilePath { get; }
}

public interface IHistoryRepository
{
    string DatabaseFilePath { get; }
    Task InitializeAsync(CancellationToken ct = default);
    Task AddActivityAsync(ActivityHistoryEntry entry, CancellationToken ct = default);
    Task<List<ActivityHistoryEntry>> GetActivitiesAsync(OperationType? filter = null, int limit = 500, CancellationToken ct = default);
    Task AddBackupAsync(BackupRecord record, CancellationToken ct = default);
    Task UpdateBackupAsync(BackupRecord record, CancellationToken ct = default);
    Task DeleteBackupRecordAsync(string id, CancellationToken ct = default);
    Task<BackupRecord?> GetBackupAsync(string id, CancellationToken ct = default);
    Task<List<BackupRecord>> GetBackupsAsync(CancellationToken ct = default);
    Task AddRestoreAsync(RestoreRecord record, CancellationToken ct = default);
    Task<List<RestoreRecord>> GetRestoresAsync(CancellationToken ct = default);
    Task SaveScheduleAsync(ScheduledMaintenanceTask task, CancellationToken ct = default);
    Task DeleteScheduleAsync(string id, CancellationToken ct = default);
    Task<List<ScheduledMaintenanceTask>> GetSchedulesAsync(CancellationToken ct = default);
    Task SetMetricAsync(string key, string value, CancellationToken ct = default);
    Task<string?> GetMetricAsync(string key, CancellationToken ct = default);
    Task<long> GetDatabaseSizeBytesAsync(CancellationToken ct = default);
    Task CompactDatabaseAsync(CancellationToken ct = default);
    Task ClearHistoryAsync(CancellationToken ct = default);
}

public interface ILogReaderService
{
    string LogsDirectory { get; }
    Task<List<StructuredLogEntry>> ReadRecentLogsAsync(int maxEntries = 400, string? levelFilter = null, CancellationToken ct = default);
}
