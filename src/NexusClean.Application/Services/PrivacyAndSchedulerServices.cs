using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class PrivacyCleanerService : IPrivacyCleanerService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IHistoryRepository _history;

    public PrivacyCleanerService(ISafetyPathValidator pathValidator, IShellOperationsService shell, IHistoryRepository history)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _history = history;
    }

    public List<string> GetRunningBrowsers()
    {
        var names = new[] { "chrome", "msedge", "firefox" };
        var running = new List<string>();
        foreach (var n in names)
        {
            try
            {
                if (Process.GetProcessesByName(n).Length > 0)
                    running.Add(n switch { "chrome" => "Google Chrome", "msedge" => "Microsoft Edge", _ => "Mozilla Firefox" });
            }
            catch { }
        }
        return running;
    }

    public Task<List<CleanCategoryResult>> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var results = new List<CleanCategoryResult>();

            // Safe / Standard Privacy Items
            results.Add(ScanFilesCategory(CleanCategoryType.RecentFiles, "Windows Recent File Shortcuts", "Windows",
                [Path.Combine(roaming, @"Microsoft\Windows\Recent")], [".lnk"], RiskLevel.Safe, defaultSelected: true, optIn: false, ""));

            results.Add(ScanFilesCategory(CleanCategoryType.JumpLists, "Windows Jump Lists", "Windows",
                [Path.Combine(roaming, @"Microsoft\Windows\Recent\AutomaticDestinations"), Path.Combine(roaming, @"Microsoft\Windows\Recent\CustomDestinations")],
                null, RiskLevel.Safe, defaultSelected: true, optIn: false, ""));

            results.Add(ScanFilesCategory(CleanCategoryType.BrowserHistory, "Browser History (Chrome / Edge)", "Browsers",
                FindProfileFiles(Path.Combine(local, @"Google\Chrome\User Data"), "History")
                    .Concat(FindProfileFiles(Path.Combine(local, @"Microsoft\Edge\User Data"), "History")).ToArray(),
                null, RiskLevel.Caution, defaultSelected: false, optIn: false, "Close browsers before cleaning history.", isExplicitFileList: true));

            // Sensitive Opt-In Items (Unchecked by default with explicit warning)
            results.Add(ScanFilesCategory(CleanCategoryType.WebCookies, "Browser Cookies (Logs you out of sites)", "Sensitive",
                FindProfileFiles(Path.Combine(local, @"Google\Chrome\User Data"), @"Network\Cookies")
                    .Concat(FindProfileFiles(Path.Combine(local, @"Microsoft\Edge\User Data"), @"Network\Cookies")).ToArray(),
                null, RiskLevel.High, defaultSelected: false, optIn: true,
                "WARNING: Clearing cookies will sign you out of active websites. Passwords are NEVER touched.", isExplicitFileList: true));

            results.Add(ScanFilesCategory(CleanCategoryType.WebSessions, "Browser Saved Sessions", "Sensitive",
                FindProfileFiles(Path.Combine(local, @"Google\Chrome\User Data"), @"Sessions")
                    .Concat(FindProfileFiles(Path.Combine(local, @"Microsoft\Edge\User Data"), @"Sessions")).ToArray(),
                null, RiskLevel.High, defaultSelected: false, optIn: true,
                "WARNING: Clearing sessions will close saved open tabs. Passwords and bookmarks are NEVER touched."));

            return results;
        }, ct);
    }

    public async Task<CleanExecutionResult> CleanAsync(
        IEnumerable<CleanCategoryResult> selectedCategories,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var result = new CleanExecutionResult { OperationType = OperationType.PrivacyClean };
        foreach (var cat in selectedCategories.Where(c => c.IsSelected))
        {
            foreach (var item in cat.Items)
            {
                if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
                // For privacy-sensitive browser files like Cookies/History, explicitly allow only verified target files
                if (_shell.IsFileInUse(item.Path))
                {
                    result.SkippedCount++;
                    result.Errors.Add(new CleanItemError { Path = item.Path, Reason = "File locked (close browser first).", WasLocked = true });
                    continue;
                }
                if (_shell.DeletePermanently(item.Path, item.IsDirectory, out var err))
                {
                    result.DeletedCount++;
                    result.ReclaimedBytes += item.SizeBytes;
                }
                else
                {
                    result.ErrorCount++;
                    result.Errors.Add(new CleanItemError { Path = item.Path, Reason = err });
                }
            }
        }
        result.CompletedAt = DateTimeOffset.UtcNow;
        result.Summary = $"Privacy Clean removed {result.DeletedCount} item(s), reclaimed {ByteFormatter.Format(result.ReclaimedBytes)}, skipped {result.SkippedCount}.";
        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = result.OperationId,
            OperationType = OperationType.PrivacyClean,
            Title = "Privacy Clean",
            ItemsAffected = result.DeletedCount,
            ItemsSkipped = result.SkippedCount,
            ErrorCount = result.ErrorCount,
            BytesReclaimed = result.ReclaimedBytes,
            Succeeded = result.ErrorCount == 0,
            Summary = result.Summary
        }, ct);
        return result;
    }

    private CleanCategoryResult ScanFilesCategory(
        CleanCategoryType type, string name, string group, string[] paths, string[]? exts,
        RiskLevel risk, bool defaultSelected, bool optIn, string warning, bool isExplicitFileList = false)
    {
        var cat = new CleanCategoryResult
        {
            Category = type,
            DisplayName = name,
            GroupKey = group,
            Risk = risk,
            IsSelected = defaultSelected,
            IsOptInSensitive = optIn,
            WarningKey = warning
        };

        foreach (var p in paths)
        {
            if (isExplicitFileList)
            {
                if (!File.Exists(p)) continue;
                var fi = new FileInfo(p);
                cat.Items.Add(new ScanItem { Path = fi.FullName, FileName = fi.Name, SizeBytes = fi.Length, LastModifiedUtc = fi.LastWriteTimeUtc, Category = type });
                cat.FileCount++;
                cat.TotalBytes += fi.Length;
            }
            else if (Directory.Exists(p))
            {
                foreach (var f in SmartCleanService.SafeEnumerateFiles(p, exts))
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        cat.Items.Add(new ScanItem { Path = fi.FullName, FileName = fi.Name, SizeBytes = fi.Length, LastModifiedUtc = fi.LastWriteTimeUtc, Category = type });
                        cat.FileCount++;
                        cat.TotalBytes += fi.Length;
                    }
                    catch { }
                }
            }
        }
        return cat;
    }

    private static string[] FindProfileFiles(string userDataDir, string relativePath)
    {
        var list = new List<string>();
        if (!Directory.Exists(userDataDir)) return [];
        try
        {
            foreach (var profile in Directory.EnumerateDirectories(userDataDir))
            {
                var name = Path.GetFileName(profile);
                if (!name.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)) continue;
                var candidate = Path.Combine(profile, relativePath);
                if (File.Exists(candidate) || Directory.Exists(candidate)) list.Add(candidate);
            }
        }
        catch { }
        return list.ToArray();
    }
}

public sealed class ScheduledMaintenanceService : BackgroundService, IScheduledMaintenanceService
{
    private readonly IHistoryRepository _history;
    private readonly ISmartCleanService _smartClean;
    private readonly ILogger<ScheduledMaintenanceService> _logger;

    public ScheduledMaintenanceService(
        IHistoryRepository history,
        ISmartCleanService smartClean,
        ILogger<ScheduledMaintenanceService> logger)
    {
        _history = history;
        _smartClean = smartClean;
        _logger = logger;
    }

    public async Task<List<ScheduledMaintenanceTask>> GetSchedulesAsync(CancellationToken ct = default)
        => await _history.GetSchedulesAsync(ct);

    public async Task SaveScheduleAsync(ScheduledMaintenanceTask task, CancellationToken ct = default)
    {
        task.NextRunAt = ComputeNextRun(task, DateTimeOffset.Now);
        await _history.SaveScheduleAsync(task, ct);
    }

    public Task DeleteScheduleAsync(string taskId, CancellationToken ct = default)
        => _history.DeleteScheduleAsync(taskId, ct);

    public async Task<CleanExecutionResult> RunNowAsync(string taskId, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var all = await _history.GetSchedulesAsync(ct);
        var task = all.FirstOrDefault(t => t.Id == taskId);
        if (task == null)
            return new CleanExecutionResult { Summary = $"Schedule '{taskId}' not found.", ErrorCount = 1 };

        var scan = await _smartClean.ScanAsync(progress, ct);
        foreach (var cat in scan)
            cat.IsSelected = task.Categories.Contains(cat.Category) && !cat.IsOptInSensitive;

        var res = await _smartClean.CleanAsync(scan, progress, ct);
        task.LastRunAt = DateTimeOffset.UtcNow;
        task.NextRunAt = ComputeNextRun(task, DateTimeOffset.Now);
        task.LastRunStatus = res.ErrorCount == 0 ? $"OK — Reclaimed {ByteFormatter.Format(res.ReclaimedBytes)}" : $"Completed with {res.ErrorCount} error(s)";
        await _history.SaveScheduleAsync(task, ct);
        return res;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                var schedules = await _history.GetSchedulesAsync(stoppingToken);
                var now = DateTimeOffset.Now;
                foreach (var s in schedules.Where(x => x.IsEnabled && x.NextRunAt.HasValue && x.NextRunAt <= now))
                {
                    _logger.LogInformation("Running due scheduled maintenance task '{Name}' ({Id})", s.Name, s.Id);
                    await RunNowAsync(s.Id, null, stoppingToken);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _logger.LogWarning(ex, "Scheduler background tick failed."); }
        }
    }

    public static DateTimeOffset ComputeNextRun(ScheduledMaintenanceTask task, DateTimeOffset fromLocal)
    {
        var baseDate = fromLocal.Date.Add(task.TimeOfDay);
        var candidate = new DateTimeOffset(baseDate, fromLocal.Offset);
        switch (task.Frequency)
        {
            case ScheduleFrequency.Daily:
                if (candidate <= fromLocal) candidate = candidate.AddDays(1);
                return candidate;
            case ScheduleFrequency.Weekly:
                while (candidate.DayOfWeek != task.DayOfWeek || candidate <= fromLocal)
                    candidate = candidate.AddDays(1);
                return candidate;
            case ScheduleFrequency.Monthly:
                var dom = Math.Clamp(task.DayOfMonth, 1, 28);
                var dt = new DateTime(fromLocal.Year, fromLocal.Month, dom).Add(task.TimeOfDay);
                var m = new DateTimeOffset(dt, fromLocal.Offset);
                if (m <= fromLocal) m = m.AddMonths(1);
                return m;
            default:
                return fromLocal.AddDays(1);
        }
    }
}
