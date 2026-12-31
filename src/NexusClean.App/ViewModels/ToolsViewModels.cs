using System.Collections.ObjectModel;
using System.Windows.Input;
using NexusClean.App.Controls;
using NexusClean.App.Mvvm;
using NexusClean.App.Services;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.App.ViewModels;

public sealed class DeepUninstallerViewModel : ObservableObject
{
    private readonly IInstalledAppsService _appsService;
    private readonly IDeepUninstallerService _uninstaller;
    private readonly ISettingsStore _settings;
    private readonly NotificationService _notify;

    private List<InstalledApplication> _allApps = [];
    private string _searchQuery = string.Empty;
    private bool _includeSystemComponents;
    private bool _createRestorePoint;
    private bool _isBusy;
    private string _status = "Loading installed applications...";
    private InstalledApplication? _selectedApp;
    private string _forcedTargetPath = string.Empty;
    private UninstallSession? _activeSession;
    private string _reportSummary = string.Empty;
    private int _activeTabIndex;

    public ObservableCollection<InstalledApplication> FilteredApps { get; } = [];
    public ObservableCollection<LeftoverFileItem> LeftoverFiles { get; } = [];
    public ObservableCollection<LeftoverRegistryItem> LeftoverRegistry { get; } = [];

    public string SearchQuery { get => _searchQuery; set { SetProperty(ref _searchQuery, value); ApplyFilter(); } }
    public bool IncludeSystemComponents { get => _includeSystemComponents; set { SetProperty(ref _includeSystemComponents, value); _ = LoadAppsAsync(); } }
    public bool CreateRestorePoint { get => _createRestorePoint; set => SetProperty(ref _createRestorePoint, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public InstalledApplication? SelectedApp { get => _selectedApp; set => SetProperty(ref _selectedApp, value); }
    public string ForcedTargetPath { get => _forcedTargetPath; set => SetProperty(ref _forcedTargetPath, value); }
    public string ReportSummary { get => _reportSummary; set => SetProperty(ref _reportSummary, value); }
    public int ActiveTabIndex { get => _activeTabIndex; set => SetProperty(ref _activeTabIndex, value); }

    public ICommand RefreshCommand { get; }
    public ICommand StandardUninstallCommand { get; }
    public ICommand ForcedScanCommand { get; }
    public ICommand BrowseExeCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand CleanLeftoversCommand { get; }

    public DeepUninstallerViewModel(IInstalledAppsService appsService, IDeepUninstallerService uninstaller, ISettingsStore settings, NotificationService notify)
    {
        _appsService = appsService;
        _uninstaller = uninstaller;
        _settings = settings;
        _notify = notify;
        _createRestorePoint = settings.Current.AutoCreateRestorePointOnUninstall;

        RefreshCommand = new AsyncRelayCommand(LoadAppsAsync);
        StandardUninstallCommand = new AsyncRelayCommand(RunStandardUninstallAsync, () => !IsBusy && SelectedApp != null);
        ForcedScanCommand = new AsyncRelayCommand(RunForcedScanAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(ForcedTargetPath));
        BrowseExeCommand = new RelayCommand(BrowseExe);
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        CleanLeftoversCommand = new AsyncRelayCommand(CleanLeftoversAsync, () => !IsBusy && _activeSession != null && (LeftoverFiles.Any(f => f.IsSelected) || LeftoverRegistry.Any(r => r.IsSelected)));
    }

    public async Task LoadAppsAsync()
    {
        IsBusy = true;
        Status = "Reading Windows uninstall registry & Store packages...";
        try
        {
            _allApps = await _appsService.GetInstalledApplicationsAsync(IncludeSystemComponents);
            ApplyFilter();
            Status = $"{_allApps.Count} installed application(s) detected.";
        }
        finally { IsBusy = false; }
    }

    private void ApplyFilter()
    {
        var q = SearchQuery.Trim();
        var filtered = string.IsNullOrWhiteSpace(q)
            ? _allApps
            : _allApps.Where(a => a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                  a.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        FilteredApps.Clear();
        foreach (var a in filtered) FilteredApps.Add(a);
    }

    private async Task RunStandardUninstallAsync()
    {
        if (SelectedApp == null) return;
        var ok = ConfirmationDialog.Confirm(
            $"Uninstall {SelectedApp.Name}?",
            $"NEXUS CLEAN will back up its uninstall registry key{(CreateRestorePoint ? ", attempt a Windows System Restore Point," : "")} launch the official uninstaller, and then scan for verified leftovers.",
            $"Publisher: {SelectedApp.Publisher}\nVersion: {SelectedApp.Version}\nCommand: {SelectedApp.UninstallString}");
        if (!ok) return;

        IsBusy = true;
        ReportSummary = string.Empty;
        try
        {
            var prog = new Progress<string>(msg => Status = msg);
            _activeSession = await _uninstaller.StartStandardUninstallAsync(SelectedApp, CreateRestorePoint, prog);
            PopulateLeftovers(_activeSession);
            ActiveTabIndex = 2;
            Status = $"Found {_activeSession.LeftoverFiles.Count} leftover file item(s) and {_activeSession.LeftoverRegistryKeys.Count} registry key(s).";
        }
        finally { IsBusy = false; }
    }

    private async Task RunForcedScanAsync()
    {
        IsBusy = true;
        ReportSummary = string.Empty;
        try
        {
            var prog = new Progress<string>(msg => Status = msg);
            _activeSession = await _uninstaller.StartForcedUninstallScanAsync(ForcedTargetPath, null, prog);
            PopulateLeftovers(_activeSession);
            ActiveTabIndex = 2;
            Status = $"Forced scan found {_activeSession.LeftoverFiles.Count} file item(s) and {_activeSession.LeftoverRegistryKeys.Count} registry key(s) matching verified identity.";
        }
        finally { IsBusy = false; }
    }

    private async Task CleanLeftoversAsync()
    {
        if (_activeSession == null) return;
        var files = LeftoverFiles.Where(f => f.IsSelected).ToList();
        var regs = LeftoverRegistry.Where(r => r.IsSelected).ToList();

        var ok = ConfirmationDialog.Confirm(
            "Confirm Leftover Cleanup",
            $"Remove {files.Count} leftover file/folder item(s) and {regs.Count} registry key(s) for '{_activeSession.TargetApp.Name}'?",
            "Every selected registry key will be exported as a SHA-256 verified .reg backup in Restore Center before deletion.",
            isDestructive: true);
        if (!ok) return;

        IsBusy = true;
        try
        {
            var report = await _uninstaller.CleanLeftoversAsync(_activeSession, files, regs, DeletionMode.RecycleBin);
            ReportSummary = string.Join("\n", report.Messages);
            _notify.Push("Uninstall Cleanup Complete", report.Messages.FirstOrDefault() ?? "Done.", report.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
            LeftoverFiles.Clear();
            LeftoverRegistry.Clear();
            await LoadAppsAsync();
        }
        finally { IsBusy = false; }
    }

    private void PopulateLeftovers(UninstallSession session)
    {
        LeftoverFiles.Clear();
        foreach (var f in session.LeftoverFiles) LeftoverFiles.Add(f);
        LeftoverRegistry.Clear();
        foreach (var r in session.LeftoverRegistryKeys) LeftoverRegistry.Add(r);
    }

    private void BrowseExe()
    {
        using var dlg = new System.Windows.Forms.OpenFileDialog { Filter = "Programs & Shortcuts|*.exe;*.lnk|All Files|*.*" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) ForcedTargetPath = dlg.FileName;
    }

    private void BrowseFolder()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Select leftover application folder" };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) ForcedTargetPath = dlg.SelectedPath;
    }
}

public sealed class DropZoneViewModel : ObservableObject
{
    private readonly IDropZoneService _service;
    private readonly NotificationService _notify;

    private DeletionMode _mode = DeletionMode.RecycleBin;
    private int _securePasses = 1;
    private bool _isBusy;
    private string _status = "Drag and drop files, folders, or shortcuts into the zone above.";
    private string _resultSummary = string.Empty;

    public ObservableCollection<DropZoneItem> Items { get; } = [];
    public DeletionMode Mode { get => _mode; set { SetProperty(ref _mode, value); OnPropertyChanged(nameof(IsSecureMode)); OnPropertyChanged(nameof(IsPermanentOrSecure)); } }
    public int SecurePasses { get => _securePasses; set => SetProperty(ref _securePasses, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string ResultSummary { get => _resultSummary; set => SetProperty(ref _resultSummary, value); }
    public bool IsSecureMode => Mode == DeletionMode.SecureErase;
    public bool IsPermanentOrSecure => Mode != DeletionMode.RecycleBin;

    public ICommand ExecuteCommand { get; }
    public ICommand ClearCommand { get; }
    public ICommand BrowseFilesCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand SetModeCommand { get; }

    public DropZoneViewModel(IDropZoneService service, NotificationService notify)
    {
        _service = service;
        _notify = notify;
        ExecuteCommand = new AsyncRelayCommand(ExecuteAsync, () => !IsBusy && Items.Any(i => i.IsSelected && !i.IsProtected));
        ClearCommand = new RelayCommand(() => { Items.Clear(); ResultSummary = string.Empty; Status = "Drop queue cleared."; });
        BrowseFilesCommand = new AsyncRelayCommand(BrowseFilesAsync);
        BrowseFolderCommand = new AsyncRelayCommand(BrowseFolderAsync);
        SetModeCommand = new RelayCommand<string>(m => { if (Enum.TryParse<DeletionMode>(m, out var parsed)) Mode = parsed; });
    }

    public async Task AddDroppedPathsAsync(IEnumerable<string> paths)
    {
        IsBusy = true;
        Status = "Inspecting dropped items & verifying protected paths...";
        try
        {
            var inspected = await _service.InspectPathsAsync(paths);
            foreach (var item in inspected)
            {
                if (!Items.Any(x => x.Path.Equals(item.Path, StringComparison.OrdinalIgnoreCase)))
                    Items.Add(item);
            }
            var blocked = Items.Count(i => i.IsProtected);
            Status = $"{Items.Count} item(s) staged ({ByteFormatter.Format(Items.Where(i => !i.IsProtected).Sum(i => i.SizeBytes))} deletable, {blocked} protected/blocked).";
        }
        finally { IsBusy = false; }
    }

    private async Task BrowseFilesAsync()
    {
        using var dlg = new System.Windows.Forms.OpenFileDialog { Multiselect = true };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            await AddDroppedPathsAsync(dlg.FileNames);
    }

    private async Task BrowseFolderAsync()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog();
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            await AddDroppedPathsAsync([dlg.SelectedPath]);
    }

    private async Task ExecuteAsync()
    {
        var targets = Items.Where(i => i.IsSelected && !i.IsProtected).ToList();
        if (targets.Count == 0) return;

        var totalBytes = targets.Sum(t => t.SizeBytes);
        var warning = Mode switch
        {
            DeletionMode.Permanent => "IRREVERSIBLE: Items will bypass the Windows Recycle Bin and be deleted immediately.",
            DeletionMode.SecureErase => "IRREVERSIBLE: Files will be overwritten and permanently deleted. Note: SSD/NVMe wear-leveling prevents guaranteed physical unrecoverability.",
            _ => null
        };

        var ok = ConfirmationDialog.Confirm(
            $"Confirm Drop Zone — {Mode}",
            $"Process {targets.Count} item(s) totaling {ByteFormatter.Format(totalBytes)}?",
            string.Join("\n", targets.Take(5).Select(t => $"• {t.Path}")) + (targets.Count > 5 ? $"\n...and {targets.Count - 5} more" : ""),
            warning,
            isDestructive: Mode != DeletionMode.RecycleBin,
            requireExplicitAck: Mode != DeletionMode.RecycleBin,
            ackLabel: "I understand this deletion bypasses the Recycle Bin and cannot be undone.");
        if (!ok) return;

        IsBusy = true;
        try
        {
            var res = await _service.ExecuteDeletionAsync(targets, Mode, SecurePasses);
            ResultSummary = $"Deleted: {res.DeletedCount} • Blocked: {res.SkippedProtectedCount} • Errors: {res.ErrorCount} • Reclaimed: {ByteFormatter.Format(res.ReclaimedBytes)}";
            Status = ResultSummary;
            _notify.Push("Drop Zone Complete", ResultSummary, res.ErrorCount == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning);
            foreach (var d in targets) Items.Remove(d);
        }
        finally { IsBusy = false; }
    }
}

public sealed class DiskAnalyzerViewModel : ObservableObject
{
    private readonly IDiskAnalyzerService _analyzer;
    private readonly IShellOperationsService _shell;
    private readonly IReportExportService _exporter;
    private readonly ISystemTelemetryService _telemetry;
    private readonly NotificationService _notify;
    private CancellationTokenSource? _cts;

    private string _selectedRoot = "C:\\";
    private bool _isBusy;
    private string _status = "Select a drive or folder to analyze storage usage.";
    private DiskAnalysisResult? _lastResult;
    private DiskNode? _currentNode;
    private string _searchQuery = string.Empty;

    public ObservableCollection<string> AvailableRoots { get; } = [];
    public ObservableCollection<DiskNode> TreeMapChildren { get; } = [];
    public ObservableCollection<DiskNode> LargestFolders { get; } = [];
    public ObservableCollection<DiskNode> LargestFiles { get; } = [];
    public ObservableCollection<ExtensionStat> Extensions { get; } = [];

    public string SelectedRoot { get => _selectedRoot; set => SetProperty(ref _selectedRoot, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string CurrentBreadcrumb => _currentNode?.FullPath ?? SelectedRoot;
    public string SearchQuery { get => _searchQuery; set { SetProperty(ref _searchQuery, value); ApplyFilter(); } }

    public ICommand AnalyzeCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand BrowseFolderCommand { get; }
    public ICommand NavigateUpCommand { get; }
    public ICommand OpenLocationCommand { get; }
    public ICommand ExportCsvCommand { get; }
    public ICommand ExportPdfCommand { get; }

    public DiskAnalyzerViewModel(IDiskAnalyzerService analyzer, IShellOperationsService shell, IReportExportService exporter, ISystemTelemetryService telemetry, NotificationService notify)
    {
        _analyzer = analyzer;
        _shell = shell;
        _exporter = exporter;
        _telemetry = telemetry;
        _notify = notify;

        foreach (var d in _telemetry.GetDrives()) AvailableRoots.Add(d.Name + "\\");
        if (AvailableRoots.Count > 0) SelectedRoot = AvailableRoots[0];

        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync, () => !IsBusy);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        BrowseFolderCommand = new RelayCommand(() =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                if (!AvailableRoots.Contains(dlg.SelectedPath)) AvailableRoots.Add(dlg.SelectedPath);
                SelectedRoot = dlg.SelectedPath;
            }
        });
        NavigateUpCommand = new RelayCommand(NavigateUp, () => _currentNode != null && _lastResult != null && _currentNode != _lastResult.RootNode);
        OpenLocationCommand = new RelayCommand<string>(p => { if (!string.IsNullOrEmpty(p)) _shell.RevealInExplorer(p); });
        ExportCsvCommand = new AsyncRelayCommand(() => ExportAsync(isPdf: false), () => _lastResult != null);
        ExportPdfCommand = new AsyncRelayCommand(() => ExportAsync(isPdf: true), () => _lastResult != null);
    }

    public void DrillIntoNode(DiskNode node)
    {
        if (!node.IsDirectory || node.Children.Count == 0) return;
        _currentNode = node;
        TreeMapChildren.Clear();
        foreach (var c in node.Children) TreeMapChildren.Add(c);
        OnPropertyChanged(nameof(CurrentBreadcrumb));
    }

    private void NavigateUp()
    {
        if (_lastResult == null || _currentNode == null) return;
        _currentNode = _lastResult.RootNode;
        TreeMapChildren.Clear();
        foreach (var c in _currentNode.Children) TreeMapChildren.Add(c);
        OnPropertyChanged(nameof(CurrentBreadcrumb));
    }

    private async Task AnalyzeAsync()
    {
        IsBusy = true;
        _cts = new CancellationTokenSource();
        try
        {
            var prog = new Progress<ScanProgress>(p => Status = $"{p.Stage}: {p.ItemsScanned:N0} files — {p.CurrentPath}");
            _lastResult = await _analyzer.AnalyzeAsync(SelectedRoot, prog, _cts.Token);
            _currentNode = _lastResult.RootNode;
            TreeMapChildren.Clear();
            foreach (var c in _currentNode.Children) TreeMapChildren.Add(c);
            Extensions.Clear();
            foreach (var e in _lastResult.Extensions) Extensions.Add(e);
            ApplyFilter();
            OnPropertyChanged(nameof(CurrentBreadcrumb));
            Status = $"Analyzed {ByteFormatter.Format(_lastResult.TotalAnalyzedBytes)} across {_lastResult.TotalFiles:N0} files in {_lastResult.Elapsed.TotalSeconds:0.0}s ({_lastResult.AccessErrors} inaccessible skipped).";
        }
        catch (OperationCanceledException) { Status = "Analysis cancelled."; }
        finally { IsBusy = false; _cts?.Dispose(); _cts = null; }
    }

    private void ApplyFilter()
    {
        if (_lastResult == null) return;
        var q = SearchQuery.Trim();
        LargestFolders.Clear();
        foreach (var f in _lastResult.LargestFolders.Where(x => string.IsNullOrEmpty(q) || x.FullPath.Contains(q, StringComparison.OrdinalIgnoreCase)))
            LargestFolders.Add(f);
        LargestFiles.Clear();
        foreach (var f in _lastResult.LargestFiles.Where(x => string.IsNullOrEmpty(q) || x.FullPath.Contains(q, StringComparison.OrdinalIgnoreCase)))
            LargestFiles.Add(f);
    }

    private async Task ExportAsync(bool isPdf)
    {
        if (_lastResult == null) return;
        using var dlg = new System.Windows.Forms.SaveFileDialog
        {
            Filter = isPdf ? "PDF Report|*.pdf" : "CSV Spreadsheet|*.csv",
            FileName = $"nexus-disk-analysis-{DateTime.Now:yyyyMMdd}.{(isPdf ? "pdf" : "csv")}"
        };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        if (isPdf) await _exporter.ExportDiskAnalysisPdfAsync(dlg.FileName, _lastResult);
        else await _exporter.ExportDiskAnalysisCsvAsync(dlg.FileName, _lastResult);
        _notify.Push("Export Complete", $"Saved report to {dlg.FileName}", NotificationSeverity.Success);
    }
}

public sealed class LargeFilesViewModel : ObservableObject
{
    private readonly ILargeFilesService _service;
    private readonly IShellOperationsService _shell;
    private readonly NotificationService _notify;
    private CancellationTokenSource? _cts;

    private string _targetFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private long _minSizeMb = 100;
    private bool _isBusy;
    private string _status = "Choose a folder and minimum size to locate large files.";

    public ObservableCollection<LargeFileItem> Items { get; } = [];
    public string TargetFolder { get => _targetFolder; set => SetProperty(ref _targetFolder, value); }
    public long MinSizeMb { get => _minSizeMb; set => SetProperty(ref _minSizeMb, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ICommand ScanCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand OpenLocationCommand { get; }

    public LargeFilesViewModel(ILargeFilesService service, IShellOperationsService shell, NotificationService notify)
    {
        _service = service;
        _shell = shell;
        _notify = notify;
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => !IsBusy && Items.Any(i => i.IsSelected));
        BrowseCommand = new RelayCommand(() =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) TargetFolder = dlg.SelectedPath;
        });
        OpenLocationCommand = new RelayCommand<LargeFileItem>(i => { if (i != null) _shell.RevealInExplorer(i.FullPath); });
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        _cts = new CancellationTokenSource();
        Items.Clear();
        try
        {
            var prog = new Progress<ScanProgress>(p => Status = $"{p.ItemsScanned:N0} files scanned...");
            var res = await _service.ScanAsync([TargetFolder], Math.Max(1, MinSizeMb) * 1024L * 1024L, prog, _cts.Token);
            foreach (var i in res) Items.Add(i);
            Status = $"Found {res.Count} file(s) ≥ {MinSizeMb} MB ({ByteFormatter.Format(res.Sum(x => x.SizeBytes))}).";
        }
        finally { IsBusy = false; _cts?.Dispose(); _cts = null; }
    }

    private async Task DeleteAsync()
    {
        var sel = Items.Where(i => i.IsSelected).ToList();
        if (sel.Count == 0) return;
        if (!ConfirmationDialog.Confirm("Move Large Files to Recycle Bin?",
            $"Move {sel.Count} file(s) ({ByteFormatter.Format(sel.Sum(x => x.SizeBytes))}) to the Recycle Bin?")) return;

        var res = await _service.DeleteAsync(sel, DeletionMode.RecycleBin);
        _notify.Push("Large Files Cleanup", res.Summary, NotificationSeverity.Success);
        foreach (var s in sel) Items.Remove(s);
        Status = res.Summary;
    }
}

public sealed class EmptyFoldersViewModel : ObservableObject
{
    private readonly IEmptyFoldersService _service;
    private readonly IShellOperationsService _shell;
    private readonly NotificationService _notify;

    private string _targetFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private bool _isBusy;
    private string _status = "Select a folder to locate empty subdirectories.";

    public ObservableCollection<EmptyFolderItem> Items { get; } = [];
    public string TargetFolder { get => _targetFolder; set => SetProperty(ref _targetFolder, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public ICommand ScanCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand OpenLocationCommand { get; }

    public EmptyFoldersViewModel(IEmptyFoldersService service, IShellOperationsService shell, NotificationService notify)
    {
        _service = service;
        _shell = shell;
        _notify = notify;
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        DeleteCommand = new AsyncRelayCommand(DeleteAsync, () => !IsBusy && Items.Any(i => i.IsSelected));
        BrowseCommand = new RelayCommand(() =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) TargetFolder = dlg.SelectedPath;
        });
        OpenLocationCommand = new RelayCommand<EmptyFolderItem>(i => { if (i != null) _shell.RevealInExplorer(i.FullPath); });
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        Items.Clear();
        try
        {
            var res = await _service.ScanAsync([TargetFolder]);
            foreach (var i in res) Items.Add(i);
            Status = $"Found {res.Count} empty folder(s).";
        }
        finally { IsBusy = false; }
    }

    private async Task DeleteAsync()
    {
        var sel = Items.Where(i => i.IsSelected).ToList();
        if (sel.Count == 0) return;
        if (!ConfirmationDialog.Confirm("Remove Empty Folders?", $"Delete {sel.Count} selected empty folder(s)?")) return;
        var res = await _service.DeleteAsync(sel);
        _notify.Push("Empty Folders Cleanup", res.Summary, NotificationSeverity.Success);
        foreach (var s in sel) Items.Remove(s);
        Status = res.Summary;
    }
}
