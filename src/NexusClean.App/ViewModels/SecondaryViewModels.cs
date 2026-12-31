using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using NexusClean.App.Controls;
using NexusClean.App.Mvvm;
using NexusClean.App.Services;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.App.ViewModels;

public sealed class StartupManagerViewModel : ObservableObject
{
    private readonly IStartupManagerService _service;
    private readonly IShellOperationsService _shell;
    private readonly NotificationService _notify;
    private bool _isBusy;
    private string _status = "Ready";

    public ObservableCollection<StartupItem> Items { get; } = [];
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ICommand RefreshCommand { get; }
    public ICommand ToggleItemCommand { get; }
    public ICommand OpenLocationCommand { get; }
    public ICommand ShowPropertiesCommand { get; }

    public StartupManagerViewModel(IStartupManagerService service, IShellOperationsService shell, NotificationService notify)
    {
        _service = service;
        _shell = shell;
        _notify = notify;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        ToggleItemCommand = new AsyncRelayCommand<StartupItem>(ToggleAsync);
        OpenLocationCommand = new RelayCommand<StartupItem>(i => { if (i != null && File.Exists(i.ExecutablePath)) _shell.RevealInExplorer(i.ExecutablePath); });
        ShowPropertiesCommand = new RelayCommand<StartupItem>(i => { if (i != null && File.Exists(i.ExecutablePath)) _shell.ShowFileProperties(i.ExecutablePath); });
    }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        Status = "Enumerating startup entries & verifying digital signatures...";
        try
        {
            var list = await _service.GetStartupItemsAsync();
            Items.Clear();
            foreach (var i in list) Items.Add(i);
            Status = $"{list.Count} startup item(s) ({list.Count(x => x.IsEnabled)} enabled, {list.Count(x => x.IsProtectedSystem)} protected).";
        }
        finally { IsBusy = false; }
    }

    private async Task ToggleAsync(StartupItem? item)
    {
        if (item == null) return;
        var targetState = !item.IsEnabled;
        var (ok, msg) = await _service.SetStartupEnabledAsync(item, targetState);
        _notify.Push(ok ? "Startup Updated" : "Action Blocked", msg, ok ? NotificationSeverity.Success : NotificationSeverity.Warning);
        await RefreshAsync();
    }
}

public sealed class PrivacyCleanerViewModel : ObservableObject
{
    private readonly IPrivacyCleanerService _service;
    private readonly NotificationService _notify;
    private bool _isBusy;
    private string _status = "Scan to detect browsing history and Windows activity traces.";
    private string _runningBrowsersWarning = string.Empty;

    public ObservableCollection<CleanCategoryResult> StandardItems { get; } = [];
    public ObservableCollection<CleanCategoryResult> SensitiveItems { get; } = [];
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string RunningBrowsersWarning { get => _runningBrowsersWarning; set => SetProperty(ref _runningBrowsersWarning, value); }

    public ICommand ScanCommand { get; }
    public ICommand CleanCommand { get; }

    public PrivacyCleanerViewModel(IPrivacyCleanerService service, NotificationService notify)
    {
        _service = service;
        _notify = notify;
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && (StandardItems.Any(x => x.IsSelected) || SensitiveItems.Any(x => x.IsSelected)));
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        StandardItems.Clear();
        SensitiveItems.Clear();
        try
        {
            var running = _service.GetRunningBrowsers();
            RunningBrowsersWarning = running.Count > 0 ? $"Close running browser(s) before cleaning: {string.Join(", ", running)}" : string.Empty;
            var res = await _service.ScanAsync();
            foreach (var c in res)
            {
                if (c.IsOptInSensitive) SensitiveItems.Add(c);
                else StandardItems.Add(c);
            }
            Status = $"Found {ByteFormatter.Format(res.Sum(r => r.TotalBytes))} in privacy traces. Passwords are NEVER included.";
        }
        finally { IsBusy = false; }
    }

    private async Task CleanAsync()
    {
        var allSelected = StandardItems.Concat(SensitiveItems).Where(x => x.IsSelected && x.FileCount > 0).ToList();
        if (allSelected.Count == 0) return;

        bool hasSensitive = allSelected.Any(x => x.IsOptInSensitive);
        var ok = ConfirmationDialog.Confirm(
            "Confirm Privacy Clean",
            $"Clean {allSelected.Sum(x => x.FileCount)} privacy item(s)?",
            hasSensitive ? "Sensitive items selected: cookies/sessions will sign you out of websites." : "Passwords and bookmarks are never modified.",
            hasSensitive ? "WARNING: You explicitly opted in to clearing Cookies or Saved Sessions." : null,
            isDestructive: hasSensitive,
            requireExplicitAck: hasSensitive,
            ackLabel: "I understand clearing cookies/sessions will sign me out of websites.");
        if (!ok) return;

        IsBusy = true;
        try
        {
            var res = await _service.CleanAsync(allSelected);
            Status = res.Summary;
            _notify.Push("Privacy Clean", res.Summary, res.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
            await ScanAsync();
        }
        finally { IsBusy = false; }
    }
}

public sealed class RestoreCenterViewModel : ObservableObject
{
    private readonly IBackupService _backup;
    private readonly IElevationService _elevation;
    private readonly NotificationService _notify;
    private bool _isBusy;
    private string _status = "All registry and file backups are stored with SHA-256 integrity hashes.";

    public ObservableCollection<BackupRecord> Backups { get; } = [];
    public ObservableCollection<RestoreRecord> Restores { get; } = [];
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string BackupDirectory => _backup.BackupRootDirectory;

    public ICommand RefreshCommand { get; }
    public ICommand RestoreCommand { get; }
    public ICommand VerifyCommand { get; }
    public ICommand DeleteBackupCommand { get; }
    public ICommand CreateRestorePointCommand { get; }

    public RestoreCenterViewModel(IBackupService backup, IElevationService elevation, NotificationService notify)
    {
        _backup = backup;
        _elevation = elevation;
        _notify = notify;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        RestoreCommand = new AsyncRelayCommand<BackupRecord>(RestoreAsync);
        VerifyCommand = new AsyncRelayCommand<BackupRecord>(VerifyAsync);
        DeleteBackupCommand = new AsyncRelayCommand<BackupRecord>(DeleteAsync);
        CreateRestorePointCommand = new AsyncRelayCommand(CreateRestorePointAsync);
    }

    public async Task RefreshAsync()
    {
        var baks = await _backup.GetBackupsAsync();
        var rests = await _backup.GetRestoresAsync();
        Backups.Clear();
        foreach (var b in baks) Backups.Add(b);
        Restores.Clear();
        foreach (var r in rests) Restores.Add(r);
        Status = $"{baks.Count} backup(s), {rests.Count} restore record(s).";
    }

    private async Task RestoreAsync(BackupRecord? record)
    {
        if (record == null) return;
        if (!ConfirmationDialog.Confirm("Restore Backup?", $"Restore '{record.Description}' to:\n{record.OriginalPath}?")) return;
        IsBusy = true;
        try
        {
            var res = await _backup.RestoreAsync(record.Id);
            _notify.Push(res.Succeeded ? "Restore Succeeded" : "Restore Failed", res.Message, res.Succeeded ? NotificationSeverity.Success : NotificationSeverity.Error);
            Status = res.Message;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    private async Task VerifyAsync(BackupRecord? record)
    {
        if (record == null) return;
        var st = await _backup.VerifyIntegrityAsync(record.Id);
        _notify.Push("Integrity Check", $"{record.Description}: {st}", st == BackupIntegrityStatus.Verified ? NotificationSeverity.Success : NotificationSeverity.Warning);
        await RefreshAsync();
    }

    private async Task DeleteAsync(BackupRecord? record)
    {
        if (record == null) return;
        if (!ConfirmationDialog.Confirm("Delete Backup?", "Deleting this backup makes its associated operation irreversible.", isDestructive: true)) return;
        await _backup.DeleteBackupAsync(record.Id);
        await RefreshAsync();
    }

    private async Task CreateRestorePointAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
            {
                Action = ElevatedActionType.CreateRestorePoint,
                RestorePointDescription = $"NEXUS CLEAN Manual Restore Point ({DateTime.Now:yyyy-MM-dd HH:mm})"
            });
            if (res.Succeeded) await _backup.RecordExternalRestorePointAsync(res.JobId, "Manual Windows System Restore Point");
            _notify.Push("System Restore Point", res.Message, res.Succeeded ? NotificationSeverity.Success : NotificationSeverity.Warning);
            Status = res.Message;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }
}

public sealed class ScheduledMaintenanceViewModel : ObservableObject
{
    private readonly IScheduledMaintenanceService _scheduler;
    private readonly NexusClean.Windows.Services.WindowsTaskSchedulerService _winScheduler;
    private readonly NotificationService _notify;
    private string _newName = "Weekly Smart Maintenance";
    private ScheduleFrequency _newFrequency = ScheduleFrequency.Weekly;
    private string _newTime = "09:00";
    private string _status = "Configure recurring automated safe maintenance.";

    public ObservableCollection<ScheduledMaintenanceTask> Tasks { get; } = [];
    public string NewName { get => _newName; set => SetProperty(ref _newName, value); }
    public ScheduleFrequency NewFrequency { get => _newFrequency; set => SetProperty(ref _newFrequency, value); }
    public string NewTime { get => _newTime; set => SetProperty(ref _newTime, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ICommand RefreshCommand { get; }
    public ICommand AddTaskCommand { get; }
    public ICommand DeleteTaskCommand { get; }
    public ICommand RunNowCommand { get; }
    public ICommand ToggleTaskCommand { get; }

    public ScheduledMaintenanceViewModel(
        IScheduledMaintenanceService scheduler,
        NexusClean.Windows.Services.WindowsTaskSchedulerService winScheduler,
        NotificationService notify)
    {
        _scheduler = scheduler;
        _winScheduler = winScheduler;
        _notify = notify;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        AddTaskCommand = new AsyncRelayCommand(AddAsync);
        DeleteTaskCommand = new AsyncRelayCommand<ScheduledMaintenanceTask>(async t =>
        {
            if (t == null) return;
            await _winScheduler.DeleteTaskAsync(t.Id);
            await _scheduler.DeleteScheduleAsync(t.Id);
            await RefreshAsync();
        });
        RunNowCommand = new AsyncRelayCommand<ScheduledMaintenanceTask>(RunNowAsync);
        ToggleTaskCommand = new AsyncRelayCommand<ScheduledMaintenanceTask>(async t =>
        {
            if (t == null) return;
            t.IsEnabled = !t.IsEnabled;
            var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NexusClean.App.exe");
            t.RegisteredInWindowsScheduler = await _winScheduler.RegisterOrUpdateTaskAsync(t, exe);
            await _scheduler.SaveScheduleAsync(t);
            await RefreshAsync();
        });
    }

    public async Task RefreshAsync()
    {
        var list = await _scheduler.GetSchedulesAsync();
        Tasks.Clear();
        foreach (var t in list) Tasks.Add(t);
    }

    private async Task AddAsync()
    {
        if (string.IsNullOrWhiteSpace(NewName)) return;
        var tod = TimeSpan.TryParse(NewTime, out var parsed) ? parsed : new TimeSpan(9, 0, 0);
        var task = new ScheduledMaintenanceTask { Name = NewName.Trim(), Frequency = NewFrequency, TimeOfDay = tod, IsEnabled = true };
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NexusClean.App.exe");
        task.RegisteredInWindowsScheduler = await _winScheduler.RegisterOrUpdateTaskAsync(task, exe);
        await _scheduler.SaveScheduleAsync(task);
        var syncNote = task.RegisteredInWindowsScheduler ? " (synced with Windows Task Scheduler)" : " (in-app schedule active)";
        _notify.Push("Schedule Saved", $"'{task.Name}' scheduled ({task.Frequency} at {tod:hh\\:mm}){syncNote}.", NotificationSeverity.Success);
        Status = $"Saved '{task.Name}'{syncNote}.";
        await RefreshAsync();
    }

    private async Task RunNowAsync(ScheduledMaintenanceTask? task)
    {
        if (task == null) return;
        Status = $"Running '{task.Name}'...";
        var res = await _scheduler.RunNowAsync(task.Id);
        _notify.Push("Scheduled Maintenance", res.Summary, NotificationSeverity.Success);
        Status = res.Summary;
        await RefreshAsync();
    }
}

public sealed class ReportsViewModel : ObservableObject
{
    private readonly IHistoryRepository _history;
    private readonly ILogReaderService _logs;
    private readonly IReportExportService _exporter;
    private readonly NotificationService _notify;
    private string _levelFilter = "All";
    private string _status = "Activity history and structured JSON logs.";

    public ObservableCollection<ActivityHistoryEntry> Activities { get; } = [];
    public ObservableCollection<StructuredLogEntry> Logs { get; } = [];
    public string LevelFilter { get => _levelFilter; set { SetProperty(ref _levelFilter, value); _ = LoadLogsAsync(); } }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string LogsDirectory => _logs.LogsDirectory;

    public ICommand RefreshCommand { get; }
    public ICommand ExportPdfCommand { get; }
    public ICommand ExportCsvCommand { get; }
    public ICommand OpenLogsFolderCommand { get; }

    public ReportsViewModel(IHistoryRepository history, ILogReaderService logs, IReportExportService exporter, NotificationService notify)
    {
        _history = history;
        _logs = logs;
        _exporter = exporter;
        _notify = notify;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        ExportPdfCommand = new AsyncRelayCommand(() => ExportAsync(true));
        ExportCsvCommand = new AsyncRelayCommand(() => ExportAsync(false));
        OpenLogsFolderCommand = new RelayCommand(() => { try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogsDirectory}\"") { UseShellExecute = true }); } catch { } });
    }

    public async Task RefreshAsync()
    {
        var acts = await _history.GetActivitiesAsync();
        Activities.Clear();
        foreach (var a in acts) Activities.Add(a);
        await LoadLogsAsync();
        Status = $"{acts.Count} history record(s) • {Logs.Count} recent log entries.";
    }

    private async Task LoadLogsAsync()
    {
        var logList = await _logs.ReadRecentLogsAsync(300, LevelFilter);
        Logs.Clear();
        foreach (var l in logList) Logs.Add(l);
    }

    private async Task ExportAsync(bool isPdf)
    {
        using var dlg = new System.Windows.Forms.SaveFileDialog
        {
            Filter = isPdf ? "PDF Report|*.pdf" : "CSV Spreadsheet|*.csv",
            FileName = $"nexus-clean-report-{DateTime.Now:yyyyMMdd}.{(isPdf ? "pdf" : "csv")}"
        };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        if (isPdf) await _exporter.ExportHistoryPdfAsync(dlg.FileName, Activities, "NEXUS CLEAN — Maintenance & Cleanup Report");
        else await _exporter.ExportHistoryCsvAsync(dlg.FileName, Activities);
        _notify.Push("Report Exported", $"Saved to {dlg.FileName}", NotificationSeverity.Success);
    }
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settingsStore;
    private readonly IHistoryRepository _history;
    private readonly IUpdateService _updates;
    private readonly ThemeService _theme;
    private readonly LocalizationService _loc;
    private readonly NotificationService _notify;

    private AppSettings _settings;
    private string _newExcludedDir = string.Empty;
    private string _dbSizeDisplay = "0 B";
    private string _updateStatus = "Not checked yet.";
    private UpdateInfo? _latestUpdate;
    private double _downloadProgress;
    private bool _isCheckingUpdate;

    public AppSettings Settings { get => _settings; set => SetProperty(ref _settings, value); }
    public ObservableCollection<string> ExcludedDirectories { get; } = [];
    public AppThemeMode[] ThemeOptions { get; } = [AppThemeMode.Dark, AppThemeMode.Light, AppThemeMode.System];
    public string[] LanguageOptions { get; } = ["en", "ar"];
    public AnimationIntensity[] AnimationOptions { get; } = [AnimationIntensity.Full, AnimationIntensity.Reduced, AnimationIntensity.Off];
    public LayoutDensity[] DensityOptions { get; } = [LayoutDensity.Comfortable, LayoutDensity.Compact];
    public DeletionMode[] DeletionModeOptions { get; } = [DeletionMode.RecycleBin, DeletionMode.Permanent, DeletionMode.SecureErase];
    public string NewExcludedDir { get => _newExcludedDir; set => SetProperty(ref _newExcludedDir, value); }
    public string DbSizeDisplay { get => _dbSizeDisplay; set => SetProperty(ref _dbSizeDisplay, value); }
    public string UpdateStatus { get => _updateStatus; set => SetProperty(ref _updateStatus, value); }
    public double DownloadProgress { get => _downloadProgress; set => SetProperty(ref _downloadProgress, value); }
    public bool IsCheckingUpdate { get => _isCheckingUpdate; set => SetProperty(ref _isCheckingUpdate, value); }
    public bool CanDownloadUpdate => _latestUpdate is { IsUpdateAvailable: true } && !string.IsNullOrEmpty(_latestUpdate.InstallerDownloadUrl);
    public string SettingsPath => _settingsStore.SettingsFilePath;

    public ICommand SaveCommand { get; }
    public ICommand AddExclusionCommand { get; }
    public ICommand RemoveExclusionCommand { get; }
    public ICommand CompactDbCommand { get; }
    public ICommand ClearHistoryCommand { get; }
    public ICommand CheckUpdatesCommand { get; }
    public ICommand DownloadUpdateCommand { get; }

    public SettingsViewModel(
        ISettingsStore settingsStore,
        IHistoryRepository history,
        IUpdateService updates,
        ThemeService theme,
        LocalizationService loc,
        NotificationService notify)
    {
        _settingsStore = settingsStore;
        _history = history;
        _updates = updates;
        _theme = theme;
        _loc = loc;
        _notify = notify;
        _settings = settingsStore.Current;
        foreach (var d in _settings.ExcludedDirectories) ExcludedDirectories.Add(d);

        SaveCommand = new AsyncRelayCommand(SaveAsync);
        AddExclusionCommand = new RelayCommand(AddExclusion);
        RemoveExclusionCommand = new RelayCommand<string>(p => { if (p != null) ExcludedDirectories.Remove(p); });
        CompactDbCommand = new AsyncRelayCommand(async () => { await _history.CompactDatabaseAsync(); await RefreshDbSizeAsync(); _notify.Push("Database", "SQLite database compacted (VACUUM).", NotificationSeverity.Success); });
        ClearHistoryCommand = new AsyncRelayCommand(async () =>
        {
            if (ConfirmationDialog.Confirm("Clear Activity History?", "This removes all historical operation logs from SQLite (backups are preserved).", isDestructive: true))
            { await _history.ClearHistoryAsync(); await RefreshDbSizeAsync(); }
        });
        CheckUpdatesCommand = new AsyncRelayCommand(CheckUpdatesAsync);
        DownloadUpdateCommand = new AsyncRelayCommand(DownloadUpdateAsync, () => CanDownloadUpdate);
    }

    public async Task RefreshDbSizeAsync()
    {
        var bytes = await _history.GetDatabaseSizeBytesAsync();
        DbSizeDisplay = ByteFormatter.Format(bytes);
    }

    private void AddExclusion()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Exclude directory from cleaning" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !ExcludedDirectories.Contains(dlg.SelectedPath))
            ExcludedDirectories.Add(dlg.SelectedPath);
    }

    private async Task SaveAsync()
    {
        Settings.ExcludedDirectories = ExcludedDirectories.ToList();
        ApplyStartWithWindows(Settings.StartWithWindows);
        await _settingsStore.SaveAsync(Settings);
        _theme.ApplyTheme(Settings.Theme, Settings.AccentColorHex);
        _loc.ApplyLanguage(Settings.LanguageCode);
        _notify.Push("Settings Saved", "Your preferences have been applied and persisted.", NotificationSeverity.Success);
    }

    private static void ApplyStartWithWindows(bool enable)
    {
        try
        {
            using var runKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (runKey == null) return;
            if (enable)
            {
                var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NexusClean.App.exe");
                runKey.SetValue("NexusClean", $"\"{exe}\"");
            }
            else
            {
                runKey.DeleteValue("NexusClean", throwOnMissingValue: false);
            }
        }
        catch { }
    }

    private async Task CheckUpdatesAsync()
    {
        IsCheckingUpdate = true;
        UpdateStatus = "Checking GitHub Releases...";
        try
        {
            _latestUpdate = await _updates.CheckForUpdatesAsync();
            if (!string.IsNullOrEmpty(_latestUpdate.ErrorMessage))
                UpdateStatus = _latestUpdate.ErrorMessage;
            else if (_latestUpdate.IsUpdateAvailable)
                UpdateStatus = $"Update available: v{_latestUpdate.LatestVersion} (current v{_latestUpdate.CurrentVersion}).";
            else
                UpdateStatus = $"You are up to date (v{_latestUpdate.CurrentVersion}).";
            OnPropertyChanged(nameof(CanDownloadUpdate));
            CommandManager.InvalidateRequerySuggested();
        }
        finally { IsCheckingUpdate = false; }
    }

    private async Task DownloadUpdateAsync()
    {
        if (_latestUpdate == null) return;
        IsCheckingUpdate = true;
        UpdateStatus = "Downloading & verifying SHA-256 checksum...";
        try
        {
            var prog = new Progress<double>(p => DownloadProgress = p);
            var res = await _updates.DownloadAndVerifyUpdateAsync(_latestUpdate, prog);
            UpdateStatus = $"{res.Message} {res.SignatureSummary}";
            if (res.Succeeded)
            {
                _notify.Push("Update Verified", res.Message, NotificationSeverity.Success);
                if (ConfirmationDialog.Confirm("Launch Update Installer?",
                    $"SHA-256 verified:\n{res.ComputedSha256}\n\nSignature: {res.SignatureSummary}\n\nLaunch installer now?",
                    res.LocalFilePath))
                {
                    Process.Start(new ProcessStartInfo(res.LocalFilePath) { UseShellExecute = true });
                }
            }
            else
            {
                _notify.Push("Update Blocked", res.Message, NotificationSeverity.Error);
            }
        }
        finally { IsCheckingUpdate = false; }
    }
}

public sealed class AboutDeveloperViewModel : ObservableObject
{
    private readonly IUpdateService _updates;
    private readonly NotificationService _notify;
    private string _updateMessage = string.Empty;

    public string Version => _updates.CurrentVersion;
    public string BuildNumber => "1.0.0.20261231";
    public string DeveloperName => "Eng. Dhiaa Abdulrahman Al-Hmiri";
    public string ProfessionalTitle => "IT Engineer | Software Developer | Graphic Designer";
    public string GitHubUser => "En-Dhiaa";
    public string RepositoryUrl => "https://github.com/En-Dhiaa/NEXUS-CLEAN";
    public string ReleasesUrl => "https://github.com/En-Dhiaa/NEXUS-CLEAN/releases";
    public string PortfolioUrl => "https://en-dhiaa.surge.sh/#";
    public string Location => "Sana'a, Republic of Yemen";
    public string UpdateMessage { get => _updateMessage; set => SetProperty(ref _updateMessage, value); }

    public ICommand OpenUrlCommand { get; }
    public ICommand CheckUpdatesCommand { get; }

    public AboutDeveloperViewModel(IUpdateService updates, NotificationService notify)
    {
        _updates = updates;
        _notify = notify;
        OpenUrlCommand = new RelayCommand<string>(url =>
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        });
        CheckUpdatesCommand = new AsyncRelayCommand(async () =>
        {
            var info = await _updates.CheckForUpdatesAsync();
            UpdateMessage = !string.IsNullOrEmpty(info.ErrorMessage) ? info.ErrorMessage
                : info.IsUpdateAvailable ? $"New version v{info.LatestVersion} available!" : $"Up to date (v{info.CurrentVersion}).";
            _notify.Push("Update Check", UpdateMessage, NotificationSeverity.Info);
        });
    }
}
