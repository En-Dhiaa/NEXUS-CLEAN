using System.Collections.ObjectModel;
using System.Windows.Input;
using NexusClean.App.Controls;
using NexusClean.App.Mvvm;
using NexusClean.App.Services;
using NexusClean.Application.Services;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.App.ViewModels;

public sealed class OverviewViewModel : ObservableObject
{
    private readonly ISystemTelemetryService _telemetry;
    private readonly ISmartCleanService _smartClean;
    private readonly IInstalledAppsService _apps;
    private readonly IStartupManagerService _startup;
    private readonly IHistoryRepository _history;
    private readonly NotificationService _notify;
    private readonly Action<string> _navigate;

    private SystemSnapshot _snapshot = new();
    private bool _isLoading;
    private bool _isRunningMaintenance;
    private string _statusMessage = "Ready";
    private string _lastScanDisplay = "Never";
    private string _lastCleanDisplay = "Never";
    private bool _showScoreBreakdown;

    public SystemSnapshot Snapshot { get => _snapshot; set => SetProperty(ref _snapshot, value); }
    public bool IsLoading { get => _isLoading; set => SetProperty(ref _isLoading, value); }
    public bool IsRunningMaintenance { get => _isRunningMaintenance; set => SetProperty(ref _isRunningMaintenance, value); }
    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public string LastScanDisplay { get => _lastScanDisplay; set => SetProperty(ref _lastScanDisplay, value); }
    public string LastCleanDisplay { get => _lastCleanDisplay; set => SetProperty(ref _lastCleanDisplay, value); }
    public bool ShowScoreBreakdown { get => _showScoreBreakdown; set => SetProperty(ref _showScoreBreakdown, value); }

    public ObservableCollection<DriveTelemetry> Drives { get; } = [];
    public ObservableCollection<StorageHealthInfo> DriveHealth { get; } = [];
    public ObservableCollection<HealthScoreFactor> ScoreFactors { get; } = [];

    public ICommand RefreshCommand { get; }
    public ICommand OneClickMaintenanceCommand { get; }
    public ICommand ToggleBreakdownCommand { get; }
    public ICommand NavigateCommand { get; }

    public OverviewViewModel(
        ISystemTelemetryService telemetry,
        ISmartCleanService smartClean,
        IInstalledAppsService apps,
        IStartupManagerService startup,
        IHistoryRepository history,
        NotificationService notify,
        Action<string> navigate)
    {
        _telemetry = telemetry;
        _smartClean = smartClean;
        _apps = apps;
        _startup = startup;
        _history = history;
        _notify = notify;
        _navigate = navigate;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        OneClickMaintenanceCommand = new AsyncRelayCommand(RunOneClickAsync);
        ToggleBreakdownCommand = new RelayCommand(() => ShowScoreBreakdown = !ShowScoreBreakdown);
        NavigateCommand = new RelayCommand<string>(key => { if (!string.IsNullOrEmpty(key)) _navigate(key); });
    }

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        StatusMessage = "Refreshing system telemetry...";
        try
        {
            var snap = await _telemetry.CaptureSnapshotAsync();
            var appsTask = _apps.GetInstalledApplicationsAsync(false);
            var startupTask = _startup.GetStartupItemsAsync();
            await Task.WhenAll(appsTask, startupTask);

            snap.InstalledAppsCount = appsTask.Result.Count;
            snap.StartupAppsCount = startupTask.Result.Count(s => s.IsEnabled);

            var lastScanStr = await _history.GetMetricAsync("last_scan_at");
            var lastCleanStr = await _history.GetMetricAsync("last_clean_at");
            var lastJunkStr = await _history.GetMetricAsync("last_junk_bytes");
            var lastDupStr = await _history.GetMetricAsync("last_duplicate_bytes");

            if (DateTimeOffset.TryParse(lastScanStr, out var ls)) { snap.LastScanAt = ls; LastScanDisplay = ls.ToLocalTime().ToString("yyyy-MM-dd HH:mm"); }
            else LastScanDisplay = "Never";

            if (DateTimeOffset.TryParse(lastCleanStr, out var lc)) { snap.LastCleanAt = lc; LastCleanDisplay = lc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"); }
            else LastCleanDisplay = "Never";

            if (long.TryParse(lastJunkStr, out var jb)) snap.DetectedJunkBytes = jb;
            if (long.TryParse(lastDupStr, out var db)) snap.DuplicateFilesBytes = db;

            snap.HealthScore = HealthScoreCalculator.Calculate(snap);
            Snapshot = snap;

            Drives.Clear();
            foreach (var d in snap.Drives) Drives.Add(d);
            DriveHealth.Clear();
            foreach (var h in snap.DriveHealth) DriveHealth.Add(h);
            ScoreFactors.Clear();
            foreach (var f in snap.HealthScore.Factors) ScoreFactors.Add(f);

            StatusMessage = $"Updated at {DateTimeOffset.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Telemetry warning: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task RunOneClickAsync()
    {
        if (IsRunningMaintenance) return;
        IsRunningMaintenance = true;
        StatusMessage = "Running One-Click scan...";
        try
        {
            var cats = await _smartClean.ScanAsync();
            var eligible = cats.Where(c => c.IsSelected && !c.IsOptInSensitive && c.TotalBytes > 0).ToList();
            if (eligible.Count == 0)
            {
                _notify.Push("One-Click Maintenance", "Your system is already clean for enabled categories.", NotificationSeverity.Success);
                StatusMessage = "System already clean.";
                return;
            }

            var totalBytes = eligible.Sum(c => c.TotalBytes);
            var totalFiles = eligible.Sum(c => c.FileCount);
            var ok = ConfirmationDialog.Confirm(
                "One-Click Maintenance",
                $"Ready to clean {totalFiles:N0} eligible temporary/cache file(s) across {eligible.Count} category(ies).",
                $"Estimated recoverable space: {ByteFormatter.Format(totalBytes)}\nProtected data, passwords, documents, and Recycle Bin are excluded.");
            if (!ok)
            {
                StatusMessage = "Cancelled by user.";
                return;
            }

            var res = await _smartClean.CleanAsync(eligible);
            _notify.Push("One-Click Complete", res.Summary, res.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
            StatusMessage = res.Summary;
            await RefreshAsync();
        }
        finally
        {
            IsRunningMaintenance = false;
        }
    }
}

public sealed class SmartCleanViewModel : ObservableObject
{
    private readonly ISmartCleanService _service;
    private readonly ISettingsStore _settings;
    private readonly NotificationService _notify;
    private CancellationTokenSource? _cts;

    private bool _isBusy;
    private bool _isPaused;
    private string _stage = "Ready to scan";
    private string _currentPath = string.Empty;
    private double _progress;
    private int _scannedCount;
    private long _detectedBytes;
    private string _resultBanner = string.Empty;

    public ObservableCollection<CleanCategoryResult> Categories { get; } = [];
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public bool IsPaused { get => _isPaused; set => SetProperty(ref _isPaused, value); }
    public string Stage { get => _stage; set => SetProperty(ref _stage, value); }
    public string CurrentPath { get => _currentPath; set => SetProperty(ref _currentPath, value); }
    public double Progress { get => _progress; set => SetProperty(ref _progress, value); }
    public int ScannedCount { get => _scannedCount; set => SetProperty(ref _scannedCount, value); }
    public long DetectedBytes { get => _detectedBytes; set => SetProperty(ref _detectedBytes, value); }
    public string ResultBanner { get => _resultBanner; set => SetProperty(ref _resultBanner, value); }
    public long SelectedBytes => Categories.Where(c => c.IsSelected).Sum(c => c.TotalBytes);
    public int SelectedFiles => Categories.Where(c => c.IsSelected).Sum(c => c.FileCount);

    public ICommand ScanCommand { get; }
    public ICommand CleanCommand { get; }
    public ICommand TogglePauseCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SelectAllSafeCommand { get; }
    public ICommand ClearSelectionCommand { get; }

    public SmartCleanViewModel(ISmartCleanService service, ISettingsStore settings, NotificationService notify)
    {
        _service = service;
        _settings = settings;
        _notify = notify;

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && Categories.Any(c => c.IsSelected && c.FileCount > 0));
        TogglePauseCommand = new RelayCommand(TogglePause, () => IsBusy);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        SelectAllSafeCommand = new RelayCommand(() => { foreach (var c in Categories) c.IsSelected = c.Risk == RiskLevel.Safe && !c.IsOptInSensitive; RefreshSelectionTotals(); });
        ClearSelectionCommand = new RelayCommand(() => { foreach (var c in Categories) c.IsSelected = false; RefreshSelectionTotals(); });
    }

    public void RefreshSelectionTotals()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedFiles));
        CommandManager.InvalidateRequerySuggested();
    }

    public async Task ScanAsync()
    {
        if (IsBusy) return;
        _cts = new CancellationTokenSource();
        IsBusy = true;
        IsPaused = false;
        ResultBanner = string.Empty;
        Categories.Clear();

        var prog = new Progress<ScanProgress>(p =>
        {
            Stage = p.CurrentCategory;
            CurrentPath = p.CurrentPath;
            Progress = p.PercentComplete;
            ScannedCount = p.ItemsScanned;
            DetectedBytes = p.BytesDetected;
        });

        try
        {
            var found = await _service.ScanAsync(prog, _cts.Token);
            foreach (var c in found) Categories.Add(c);
            DetectedBytes = found.Sum(c => c.TotalBytes);
            ScannedCount = found.Sum(c => c.FileCount);
            Stage = $"Scan complete — {ByteFormatter.Format(DetectedBytes)} detected across {found.Count} categories.";
            Progress = 100;
            RefreshSelectionTotals();
        }
        catch (OperationCanceledException)
        {
            Stage = "Scan cancelled.";
        }
        finally
        {
            IsBusy = false;
            IsPaused = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task CleanAsync()
    {
        var selected = Categories.Where(c => c.IsSelected && c.FileCount > 0).ToList();
        if (selected.Count == 0) return;

        var totalBytes = selected.Sum(c => c.TotalBytes);
        var totalFiles = selected.Sum(c => c.FileCount);
        var includesRb = selected.Any(c => c.Category == CleanCategoryType.RecycleBin);

        if (_settings.Current.ConfirmDestructiveActions)
        {
            var ok = ConfirmationDialog.Confirm(
                "Confirm Smart Clean",
                $"Delete {totalFiles:N0} selected item(s) across {selected.Count} category(ies)?",
                $"Estimated recoverable space: {ByteFormatter.Format(totalBytes)}",
                includesRb ? "Includes Windows Recycle Bin — emptied items cannot be recovered." : null,
                isDestructive: includesRb,
                requireExplicitAck: includesRb,
                ackLabel: "Yes, permanently empty the Windows Recycle Bin.");
            if (!ok) return;
        }

        _cts = new CancellationTokenSource();
        IsBusy = true;
        var prog = new Progress<ScanProgress>(p =>
        {
            Stage = p.CurrentCategory;
            CurrentPath = p.CurrentPath;
            Progress = p.PercentComplete;
        });

        try
        {
            var res = await _service.CleanAsync(selected, prog, _cts.Token);
            ResultBanner = res.Summary;
            Stage = "Cleanup finished";
            Progress = 100;
            _notify.Push("Smart Clean Complete", res.Summary, res.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
            await ScanAsync();
        }
        finally
        {
            IsBusy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void TogglePause()
    {
        if (IsPaused) { _service.Resume(); IsPaused = false; Stage = "Resumed..."; }
        else { _service.Pause(); IsPaused = true; Stage = "Paused"; }
    }
}

public sealed class DeepCleanViewModel : ObservableObject
{
    private readonly IDeepCleanService _service;
    private readonly NotificationService _notify;
    private CancellationTokenSource? _cts;

    private bool _isBusy;
    private string _stage = "Ready for deep scan";
    private double _progress;
    private string _resultBanner = string.Empty;

    public ObservableCollection<CleanCategoryResult> Categories { get; } = [];
    public ObservableCollection<string> ExtraFolders { get; } = [];
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Stage { get => _stage; set => SetProperty(ref _stage, value); }
    public double Progress { get => _progress; set => SetProperty(ref _progress, value); }
    public string ResultBanner { get => _resultBanner; set => SetProperty(ref _resultBanner, value); }

    public ICommand ScanCommand { get; }
    public ICommand CleanCommand { get; }
    public ICommand AddFolderCommand { get; }
    public ICommand CancelCommand { get; }

    public DeepCleanViewModel(IDeepCleanService service, NotificationService notify)
    {
        _service = service;
        _notify = notify;
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && Categories.Any(c => c.IsSelected && c.FileCount > 0));
        AddFolderCommand = new RelayCommand(AddFolder);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
    }

    private void AddFolder()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Select folder to scan for .tmp/.bak/.old/.dmp junk" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !ExtraFolders.Contains(dlg.SelectedPath))
            ExtraFolders.Add(dlg.SelectedPath);
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        _cts = new CancellationTokenSource();
        Categories.Clear();
        ResultBanner = string.Empty;
        try
        {
            var prog = new Progress<ScanProgress>(p => { Stage = p.CurrentCategory; Progress = p.PercentComplete; });
            var items = await _service.ScanAsync(ExtraFolders, prog, _cts.Token);
            foreach (var i in items) Categories.Add(i);
            Stage = $"Deep scan complete — {ByteFormatter.Format(items.Sum(x => x.TotalBytes))} detected.";
            Progress = 100;
        }
        catch (OperationCanceledException) { Stage = "Cancelled."; }
        finally { IsBusy = false; _cts?.Dispose(); _cts = null; }
    }

    private async Task CleanAsync()
    {
        var sel = Categories.Where(c => c.IsSelected && c.FileCount > 0).ToList();
        if (sel.Count == 0) return;
        if (!ConfirmationDialog.Confirm("Confirm Deep Clean",
            $"Clean {sel.Sum(x => x.FileCount):N0} item(s) ({ByteFormatter.Format(sel.Sum(x => x.TotalBytes))})?",
            "GPU shader caches will rebuild automatically when needed.", isDestructive: true))
            return;

        IsBusy = true;
        _cts = new CancellationTokenSource();
        try
        {
            var prog = new Progress<ScanProgress>(p => { Stage = p.CurrentPath; Progress = p.PercentComplete; });
            var res = await _service.CleanAsync(sel, prog, _cts.Token);
            ResultBanner = res.Summary;
            _notify.Push("Deep Clean Complete", res.Summary, res.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
        }
        finally { IsBusy = false; _cts?.Dispose(); _cts = null; }
    }
}

public sealed class DuplicateFinderViewModel : ObservableObject
{
    private readonly IDuplicateFinderService _service;
    private readonly IShellOperationsService _shell;
    private readonly NotificationService _notify;
    private CancellationTokenSource? _cts;

    private bool _isBusy;
    private bool _isPaused;
    private string _stage = "Add folders or drives to begin SHA-256 duplicate analysis";
    private double _progress;
    private string _extensionFilter = string.Empty;
    private long _minSizeKb = 1;
    private bool _excludeSystem = true;
    private bool _excludeApps = true;
    private bool _ignoreReparse = true;
    private DeletionMode _selectedMode = DeletionMode.RecycleBin;
    private DuplicateFileEntry? _selectedEntry;
    private string _statsSummary = string.Empty;

    public ObservableCollection<string> TargetPaths { get; } = [];
    public ObservableCollection<DuplicateGroup> Groups { get; } = [];
    public ObservableCollection<DuplicateFileEntry> FlattenedEntries { get; } = [];

    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public bool IsPaused { get => _isPaused; set => SetProperty(ref _isPaused, value); }
    public string Stage { get => _stage; set => SetProperty(ref _stage, value); }
    public double Progress { get => _progress; set => SetProperty(ref _progress, value); }
    public string ExtensionFilter { get => _extensionFilter; set => SetProperty(ref _extensionFilter, value); }
    public long MinSizeKb { get => _minSizeKb; set => SetProperty(ref _minSizeKb, value); }
    public bool ExcludeSystem { get => _excludeSystem; set => SetProperty(ref _excludeSystem, value); }
    public bool ExcludeApps { get => _excludeApps; set => SetProperty(ref _excludeApps, value); }
    public bool IgnoreReparse { get => _ignoreReparse; set => SetProperty(ref _ignoreReparse, value); }
    public DeletionMode SelectedMode { get => _selectedMode; set => SetProperty(ref _selectedMode, value); }
    public string StatsSummary { get => _statsSummary; set => SetProperty(ref _statsSummary, value); }
    public DuplicateFileEntry? SelectedEntry { get => _selectedEntry; set { SetProperty(ref _selectedEntry, value); OnPropertyChanged(nameof(PreviewImagePath)); } }
    public string? PreviewImagePath => SelectedEntry is { IsImage: true } && File.Exists(SelectedEntry.FullPath) ? SelectedEntry.FullPath : null;

    public ICommand AddFolderCommand { get; }
    public ICommand RemoveFolderCommand { get; }
    public ICommand ScanCommand { get; }
    public ICommand TogglePauseCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SmartSelectCommand { get; }
    public ICommand KeepOneCommand { get; }
    public ICommand ClearSelectCommand { get; }
    public ICommand DeleteSelectedCommand { get; }
    public ICommand RevealFileCommand { get; }
    public ICommand SortBySizeCommand { get; }
    public ICommand SortByDateCommand { get; }

    public DuplicateFinderViewModel(IDuplicateFinderService service, IShellOperationsService shell, NotificationService notify)
    {
        _service = service;
        _shell = shell;
        _notify = notify;

        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads)) TargetPaths.Add(downloads);

        AddFolderCommand = new RelayCommand(AddFolder);
        RemoveFolderCommand = new RelayCommand<string>(p => { if (p != null) TargetPaths.Remove(p); });
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy && TargetPaths.Count > 0);
        TogglePauseCommand = new RelayCommand(() => { if (IsPaused) { _service.Resume(); IsPaused = false; } else { _service.Pause(); IsPaused = true; } }, () => IsBusy);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        SmartSelectCommand = new RelayCommand(() => { _service.SmartSelect(Groups); RebuildFlat(); });
        KeepOneCommand = new RelayCommand(() => { _service.SelectAllExceptOriginal(Groups); RebuildFlat(); });
        ClearSelectCommand = new RelayCommand(() => { foreach (var f in FlattenedEntries) f.IsSelected = false; RebuildFlat(); });
        DeleteSelectedCommand = new AsyncRelayCommand(DeleteSelectedAsync, () => !IsBusy && FlattenedEntries.Any(f => f.IsSelected));
        RevealFileCommand = new RelayCommand<DuplicateFileEntry>(e => { if (e != null) _shell.RevealInExplorer(e.FullPath); });
        SortBySizeCommand = new RelayCommand(() => SortFlat(byDate: false));
        SortByDateCommand = new RelayCommand(() => SortFlat(byDate: true));
    }

    private void AddFolder()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Select folder or drive to scan for duplicates" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !TargetPaths.Contains(dlg.SelectedPath))
            TargetPaths.Add(dlg.SelectedPath);
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        IsPaused = false;
        _cts = new CancellationTokenSource();
        Groups.Clear();
        FlattenedEntries.Clear();
        try
        {
            var opts = new DuplicateScanOptions
            {
                TargetPaths = TargetPaths.ToList(),
                IncludedExtensions = ExtensionFilter.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).ToList(),
                MinFileSizeBytes = Math.Max(1, MinSizeKb) * 1024L,
                ExcludeSystemDirectories = ExcludeSystem,
                ExcludeApplicationDirectories = ExcludeApps,
                IgnoreReparsePoints = IgnoreReparse
            };
            var prog = new Progress<ScanProgress>(p => { Stage = $"{p.Stage}: {p.CurrentPath}"; Progress = p.PercentComplete; });
            var res = await _service.ScanAsync(opts, prog, _cts.Token);
            foreach (var g in res.Groups) Groups.Add(g);
            RebuildFlat();
            StatsSummary = $"Scanned {res.TotalFilesScanned:N0} files • {res.Groups.Count:N0} duplicate groups • {ByteFormatter.Format(res.TotalWastedBytes)} recoverable • {res.HardLinksSkipped} hard-links skipped";
            Stage = res.WasCancelled ? "Scan cancelled." : "Scan complete.";
            Progress = 100;
        }
        catch (OperationCanceledException) { Stage = "Cancelled."; }
        finally { IsBusy = false; _cts?.Dispose(); _cts = null; }
    }

    private async Task DeleteSelectedAsync()
    {
        var count = FlattenedEntries.Count(f => f.IsSelected);
        var bytes = FlattenedEntries.Where(f => f.IsSelected).Sum(f => f.SizeBytes);
        var fullGroups = Groups.Count(g => g.Files.Count > 0 && g.Files.All(f => f.IsSelected));

        var ok = ConfirmationDialog.Confirm(
            "Confirm Duplicate Deletion",
            $"Remove {count:N0} selected file(s) ({ByteFormatter.Format(bytes)}) using {SelectedMode}?",
            fullGroups > 0 ? $"CAUTION: {fullGroups} group(s) have ALL copies selected!" : "At least one copy in every group is preserved.",
            SelectedMode != DeletionMode.RecycleBin ? "Permanent / Secure deletion cannot be undone from the Recycle Bin." : null,
            isDestructive: SelectedMode != DeletionMode.RecycleBin || fullGroups > 0,
            requireExplicitAck: fullGroups > 0,
            ackLabel: "I understand I am deleting ALL copies of one or more duplicate groups.");
        if (!ok) return;

        IsBusy = true;
        try
        {
            var res = await _service.DeleteSelectedAsync(Groups, SelectedMode);
            _notify.Push("Duplicate Cleanup", res.Summary, res.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
            Stage = res.Summary;
            RebuildFlat();
        }
        finally { IsBusy = false; }
    }

    private void RebuildFlat()
    {
        var snapshot = Groups.SelectMany(g => g.Files).ToList();
        FlattenedEntries.Clear();
        foreach (var e in snapshot) FlattenedEntries.Add(e);
        CommandManager.InvalidateRequerySuggested();
    }

    private void SortFlat(bool byDate)
    {
        var ordered = byDate
            ? FlattenedEntries.OrderByDescending(f => f.ModifiedUtc).ToList()
            : FlattenedEntries.OrderByDescending(f => f.SizeBytes).ToList();
        FlattenedEntries.Clear();
        foreach (var e in ordered) FlattenedEntries.Add(e);
    }
}
