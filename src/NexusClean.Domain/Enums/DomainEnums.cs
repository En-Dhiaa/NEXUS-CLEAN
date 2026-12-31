namespace NexusClean.Domain.Enums;

public enum CleanCategoryType
{
    WindowsTemp,
    UserTemp,
    ApplicationTemp,
    CrashDumps,
    DiagnosticLogs,
    ThumbnailCache,
    RecycleBin,
    WindowsUpdateCache,
    DeliveryOptimizationCache,
    ErrorReporting,
    ChromeCache,
    EdgeCache,
    FirefoxCache,
    OfficeCache,
    AdobeCache,
    DevToolsCache,
    DesktopAppsCache,
    ShaderCache,
    StoreAppCache,
    UpgradeLogs,
    PrefetchCache,
    BrowserServiceWorkers,
    CustomJunkFiles,
    BrowserHistory,
    RecentFiles,
    JumpLists,
    RunMru,
    WebCookies,
    WebAutofill,
    WebSessions
}

public enum DeletionMode
{
    RecycleBin,
    Permanent,
    SecureErase
}

public enum OperationType
{
    SmartClean,
    DeepClean,
    DuplicateDelete,
    Uninstall,
    ForcedUninstall,
    DropZoneDelete,
    LargeFilesDelete,
    EmptyFoldersDelete,
    PrivacyClean,
    StartupChange,
    BackupRestore,
    SystemRestorePoint,
    ScheduledMaintenance
}

public enum BackupType
{
    RegistryKey,
    FileCopy,
    StartupEntry,
    RestorePointReference
}

public enum BackupIntegrityStatus
{
    Verified,
    Corrupted,
    Missing,
    ExternalRestorePoint
}

public enum RiskLevel
{
    Safe,
    Caution,
    High
}

public enum SignatureStatus
{
    Valid,
    Unsigned,
    Invalid,
    FileNotFound,
    Unknown
}

public enum StartupLocationType
{
    HkcuRun,
    HkcuRun32,
    HklmRun,
    HklmRun32,
    UserStartupFolder,
    CommonStartupFolder,
    ScheduledTask
}

public enum AppInstallSource
{
    Registry64,
    Registry32,
    RegistryUser,
    Msi,
    MsixStore,
    Unknown
}

public enum AppThemeMode
{
    Dark,
    Light,
    System
}

public enum AnimationIntensity
{
    Full,
    Reduced,
    Off
}

public enum LayoutDensity
{
    Comfortable,
    Compact
}

public enum ScheduleFrequency
{
    Daily,
    Weekly,
    Monthly
}

public enum ElevatedActionType
{
    DeleteFiles,
    DeleteRegistryKeys,
    ImportRegistryFile,
    ToggleHklmStartup,
    CreateRestorePoint
}

public enum LeftoverConfidence
{
    Exact,
    High,
    Moderate
}

public enum RegistryHiveKind
{
    Hkcu,
    Hklm
}

public enum RegistryViewKind
{
    View64,
    View32
}

public enum NotificationSeverity
{
    Info,
    Success,
    Warning,
    Error
}
