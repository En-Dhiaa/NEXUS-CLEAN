using Microsoft.Extensions.Logging;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class SmartCleanService : ISmartCleanService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IElevationService _elevation;
    private readonly ISettingsStore _settings;
    private readonly IHistoryRepository _history;
    private readonly ILogger<SmartCleanService> _logger;
    private readonly AsyncPauseTokenSource _pause = new();

    public bool IsPaused => _pause.IsPaused;
    public void Pause() => _pause.Pause();
    public void Resume() => _pause.Resume();

    public SmartCleanService(
        ISafetyPathValidator pathValidator,
        IShellOperationsService shell,
        IElevationService elevation,
        ISettingsStore settings,
        IHistoryRepository history,
        ILogger<SmartCleanService> logger)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _elevation = elevation;
        _settings = settings;
        _history = history;
        _logger = logger;
    }

    public async Task<List<CleanCategoryResult>> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        _pause.Resume();
        var targets = BuildCategoryTargets();
        var results = new List<CleanCategoryResult>();
        var minAgeHours = Math.Max(0, _settings.Current.MinFileAgeHours);
        var cutoffUtc = DateTimeOffset.UtcNow.AddHours(-minAgeHours);
        var exclusions = _settings.Current.ExcludedDirectories;
        int totalScanned = 0;
        long totalBytes = 0;

        for (int i = 0; i < targets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            await _pause.WaitWhilePausedAsync(ct);

            var def = targets[i];
            var cat = new CleanCategoryResult
            {
                Category = def.Category,
                DisplayName = def.Name,
                GroupKey = def.Group,
                Risk = def.Risk,
                RequiresElevation = def.RequiresElevation,
                IsSelected = def.SelectedByDefault,
                IsOptInSensitive = def.Category == CleanCategoryType.RecycleBin,
                WarningKey = def.Warning
            };

            if (def.IsRecycleBin)
            {
                var (bytes, count) = _shell.QueryRecycleBin();
                cat.TotalBytes = bytes;
                cat.FileCount = (int)Math.Min(int.MaxValue, count);
                if (count > 0)
                {
                    cat.Items.Add(new ScanItem
                    {
                        Path = "Windows Recycle Bin",
                        FileName = $"Recycle Bin ({count} items)",
                        SizeBytes = bytes,
                        Category = CleanCategoryType.RecycleBin,
                        IsSpecialRecycleBin = true
                    });
                }
                cat.StatusNote = count > 0 ? $"{count} item(s) — requires explicit approval" : "Empty";
                totalScanned += cat.FileCount;
                totalBytes += bytes;
                results.Add(cat);
                continue;
            }

            await Task.Run(async () =>
            {
                var anyDirExists = false;
                foreach (var dir in def.Directories)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                    anyDirExists = true;

                    foreach (var file in SafeEnumerateFiles(dir, def.AllowedExtensions))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (_pause.IsPaused) await _pause.WaitWhilePausedAsync(ct);

                        try
                        {
                            var fi = new FileInfo(file);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                            // Respect minimum file age (except explicit cache files if minAge==0)
                            if (def.RespectMinAge && minAgeHours > 0 && fi.LastWriteTimeUtc > cutoffUtc.UtcDateTime)
                                continue;

                            var validation = _pathValidator.ValidateJunkDeletion(file, exclusions);
                            if (!validation.IsAllowed) continue;

                            cat.Items.Add(new ScanItem
                            {
                                Path = validation.CanonicalPath,
                                FileName = fi.Name,
                                SizeBytes = fi.Length,
                                LastModifiedUtc = fi.LastWriteTimeUtc,
                                Category = def.Category,
                                RequiresElevation = def.RequiresElevation || validation.RequiresElevation
                            });
                            cat.FileCount++;
                            cat.TotalBytes += fi.Length;
                            totalScanned++;
                            totalBytes += fi.Length;

                            if (totalScanned % 40 == 0)
                            {
                                progress?.Report(new ScanProgress
                                {
                                    CurrentCategory = def.Name,
                                    CurrentPath = file,
                                    ItemsScanned = totalScanned,
                                    BytesDetected = totalBytes,
                                    PercentComplete = (i + 0.5) * 100.0 / targets.Count,
                                    Stage = "Scanning"
                                });
                            }
                        }
                        catch { }
                    }
                }

                if (!anyDirExists)
                {
                    cat.IsAvailable = false;
                    cat.StatusNote = "Not installed or no cache directory present";
                }
                else if (cat.FileCount == 0)
                {
                    cat.StatusNote = "Clean (no eligible files found)";
                }
            }, ct);

            progress?.Report(new ScanProgress
            {
                CurrentCategory = def.Name,
                ItemsScanned = totalScanned,
                BytesDetected = totalBytes,
                PercentComplete = (i + 1) * 100.0 / targets.Count,
                Stage = "Scanning"
            });

            results.Add(cat);
        }

        await _history.SetMetricAsync("last_scan_at", DateTimeOffset.UtcNow.ToString("O"), ct);
        await _history.SetMetricAsync("last_junk_bytes", results.Where(r => !r.IsOptInSensitive).Sum(r => r.TotalBytes).ToString(), ct);

        return results;
    }

    public async Task<CleanExecutionResult> CleanAsync(
        IEnumerable<CleanCategoryResult> selectedCategories,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var result = new CleanExecutionResult { OperationType = OperationType.SmartClean };
        var selected = selectedCategories.Where(c => c.IsSelected).ToList();
        var allItems = selected.SelectMany(c => c.Items).ToList();
        var total = Math.Max(1, allItems.Count);
        var elevatedFiles = new List<ScanItem>();
        int processed = 0;

        foreach (var cat in selected)
        {
            if (cat.Category == CleanCategoryType.RecycleBin && cat.Items.Any(i => i.IsSpecialRecycleBin))
            {
                ct.ThrowIfCancellationRequested();
                var rbSize = cat.TotalBytes;
                if (_shell.EmptyRecycleBin(showConfirmation: false))
                {
                    result.DeletedCount += cat.FileCount;
                    result.ReclaimedBytes += rbSize;
                }
                else
                {
                    result.ErrorCount++;
                    result.Errors.Add(new CleanItemError { Path = "Recycle Bin", Reason = "Failed to empty Recycle Bin." });
                }
                continue;
            }

            foreach (var item in cat.Items)
            {
                if (ct.IsCancellationRequested)
                {
                    result.WasCancelled = true;
                    break;
                }
                await _pause.WaitWhilePausedAsync(ct);

                processed++;
                progress?.Report(new ScanProgress
                {
                    CurrentCategory = cat.DisplayName,
                    CurrentPath = item.Path,
                    ItemsScanned = processed,
                    BytesDetected = result.ReclaimedBytes,
                    PercentComplete = processed * 100.0 / total,
                    Stage = "Cleaning"
                });

                var validation = _pathValidator.ValidateJunkDeletion(item.Path, _settings.Current.ExcludedDirectories);
                if (!validation.IsAllowed)
                {
                    result.SkippedCount++;
                    result.Errors.Add(new CleanItemError { Path = item.Path, Reason = validation.Reason });
                    continue;
                }

                if (_settings.Current.SkipFilesInUse && _shell.IsFileInUse(validation.CanonicalPath))
                {
                    result.SkippedCount++;
                    result.Errors.Add(new CleanItemError { Path = item.Path, Reason = "File is currently in use.", WasLocked = true });
                    continue;
                }

                if (item.RequiresElevation && !_elevation.IsCurrentProcessElevated)
                {
                    elevatedFiles.Add(item);
                    continue;
                }

                if (_shell.DeletePermanently(validation.CanonicalPath, item.IsDirectory, out var err))
                {
                    result.DeletedCount++;
                    result.ReclaimedBytes += item.SizeBytes;
                }
                else
                {
                    if (err.Contains("denied", StringComparison.OrdinalIgnoreCase))
                    {
                        result.SkippedCount++;
                        result.Errors.Add(new CleanItemError { Path = item.Path, Reason = err, WasAccessDenied = true });
                    }
                    else
                    {
                        result.ErrorCount++;
                        result.Errors.Add(new CleanItemError { Path = item.Path, Reason = err });
                    }
                }
            }
            if (result.WasCancelled) break;
        }

        // Batch any elevated items into a single UAC prompt
        if (elevatedFiles.Count > 0 && !result.WasCancelled)
        {
            var elevRes = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
            {
                Action = ElevatedActionType.DeleteFiles,
                FilePaths = elevatedFiles.Select(x => x.Path).ToList(),
                DeletionMode = DeletionMode.Permanent
            }, ct);

            if (elevRes.CancelledByUser)
            {
                result.SkippedCount += elevatedFiles.Count;
                result.Warnings.Add("Administrator items were skipped because UAC elevation was cancelled.");
            }
            else
            {
                result.DeletedCount += elevRes.SucceededCount;
                result.ErrorCount += elevRes.FailedCount;
                result.ReclaimedBytes += elevRes.ReclaimedBytes;
                foreach (var e in elevRes.Errors)
                    result.Errors.Add(new CleanItemError { Path = "Elevated", Reason = e });
            }
        }

        result.CompletedAt = DateTimeOffset.UtcNow;
        result.Summary = $"Deleted {result.DeletedCount:N0} items, reclaimed {ByteFormatter.Format(result.ReclaimedBytes)}, skipped {result.SkippedCount:N0}, errors {result.ErrorCount:N0}.";

        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = result.OperationId,
            OperationType = OperationType.SmartClean,
            Title = "Smart Clean",
            ItemsAffected = result.DeletedCount,
            ItemsSkipped = result.SkippedCount,
            ErrorCount = result.ErrorCount,
            BytesReclaimed = result.ReclaimedBytes,
            Succeeded = !result.WasCancelled && result.ErrorCount == 0,
            Summary = result.Summary,
            OccurredAt = result.CompletedAt
        }, ct);

        await _history.SetMetricAsync("last_clean_at", result.CompletedAt.ToString("O"), ct);
        _logger.LogInformation("Smart Clean completed: {Summary}", result.Summary);
        return result;
    }

    public static IEnumerable<string> SafeEnumerateFiles(string rootDir, string[]? allowedExtensions = null)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            try
            {
                var attrs = File.GetAttributes(current);
                if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch { continue; }

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(current); }
            catch { continue; }

            foreach (var f in files)
            {
                if (allowedExtensions != null && allowedExtensions.Length > 0)
                {
                    var ext = Path.GetExtension(f);
                    if (!allowedExtensions.Any(a => a.Equals(ext, StringComparison.OrdinalIgnoreCase)))
                        continue;
                }
                yield return f;
            }

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                            stack.Push(sub);
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    private sealed record CategoryTarget(
        CleanCategoryType Category,
        string Name,
        string Group,
        string[] Directories,
        RiskLevel Risk = RiskLevel.Safe,
        bool RequiresElevation = false,
        bool SelectedByDefault = true,
        bool RespectMinAge = true,
        string[]? AllowedExtensions = null,
        bool IsRecycleBin = false,
        string Warning = "");

    private static List<CategoryTarget> BuildCategoryTargets()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var userTemp = Path.GetTempPath().TrimEnd('\\', '/');

        var chromeCache = FindBrowserSubDirs(Path.Combine(local, @"Google\Chrome\User Data"), ["Cache\\Cache_Data", "Code Cache", "GPUCache"]);
        var edgeCache = FindBrowserSubDirs(Path.Combine(local, @"Microsoft\Edge\User Data"), ["Cache\\Cache_Data", "Code Cache", "GPUCache"]);
        var firefoxCache = FindFirefoxCacheDirs(Path.Combine(local, @"Mozilla\Firefox\Profiles"));

        return
        [
            new(CleanCategoryType.UserTemp, "User Temporary Files (%TEMP%)", "Windows", [userTemp]),
            new(CleanCategoryType.WindowsTemp, "Windows Temporary Files", "Windows", [Path.Combine(winDir, "Temp")], RequiresElevation: true),
            new(CleanCategoryType.CrashDumps, "Windows Crash Dumps", "Windows", [Path.Combine(local, "CrashDumps"), Path.Combine(winDir, "Minidump")], AllowedExtensions: [".dmp"]),
            new(CleanCategoryType.ErrorReporting, "Windows Error Reporting (WER)", "Windows", [Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue")]),
            new(CleanCategoryType.DiagnosticLogs, "Old Diagnostic Logs", "Windows", [Path.Combine(winDir, "Logs"), Path.Combine(local, @"Microsoft\Windows\INetCache")], AllowedExtensions: [".log", ".etl", ".tmp"], RequiresElevation: true),
            new(CleanCategoryType.ThumbnailCache, "Windows Thumbnail Cache", "Windows", [Path.Combine(local, @"Microsoft\Windows\Explorer")], AllowedExtensions: [".db"], RespectMinAge: false),
            new(CleanCategoryType.WindowsUpdateCache, "Windows Update Download Cache", "Windows", [Path.Combine(winDir, @"SoftwareDistribution\Download")], RiskLevel.Caution, RequiresElevation: true, SelectedByDefault: false),
            new(CleanCategoryType.DeliveryOptimizationCache, "Delivery Optimization Cache", "Windows", [Path.Combine(winDir, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")], RiskLevel.Caution, RequiresElevation: true, SelectedByDefault: false),
            new(CleanCategoryType.RecycleBin, "Recycle Bin (Approval Required)", "Windows", [], RiskLevel.Caution, SelectedByDefault: false, IsRecycleBin: true, Warning: "Items in the Recycle Bin will be permanently deleted."),
            new(CleanCategoryType.ChromeCache, "Google Chrome Cache", "Browsers", chromeCache, RespectMinAge: false),
            new(CleanCategoryType.EdgeCache, "Microsoft Edge Cache", "Browsers", edgeCache, RespectMinAge: false),
            new(CleanCategoryType.FirefoxCache, "Mozilla Firefox Cache", "Browsers", firefoxCache, RespectMinAge: false),
            new(CleanCategoryType.OfficeCache, "Microsoft Office Cache", "Applications", [Path.Combine(local, @"Microsoft\Office\16.0\OfficeFileCache"), Path.Combine(local, @"Microsoft\Office\OTele")]),
            new(CleanCategoryType.AdobeCache, "Adobe Temporary & Media Cache", "Applications", [Path.Combine(roaming, @"Adobe\Common\Media Cache Files"), Path.Combine(roaming, @"Adobe\Common\Media Cache")]),
            new(CleanCategoryType.DevToolsCache, "Developer Tools Cache (VS Code / pip / npm)", "Applications", [Path.Combine(roaming, @"Code\Cache"), Path.Combine(roaming, @"Code\CachedData"), Path.Combine(local, @"pip\cache"), Path.Combine(local, @"npm-cache")], SelectedByDefault: false),
            new(CleanCategoryType.DesktopAppsCache, "Desktop Apps Cache (Discord / Spotify / Teams)", "Applications", [Path.Combine(roaming, @"discord\Cache\Cache_Data"), Path.Combine(local, @"Spotify\Storage"), Path.Combine(roaming, @"Microsoft\Teams\Cache")])
        ];
    }

    internal static string[] FindBrowserSubDirs(string userDataDir, string[] relativeTargets)
    {
        var dirs = new List<string>();
        if (!Directory.Exists(userDataDir)) return [];
        try
        {
            foreach (var profile in Directory.EnumerateDirectories(userDataDir))
            {
                var name = Path.GetFileName(profile);
                if (!name.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var rel in relativeTargets)
                {
                    var full = Path.Combine(profile, rel);
                    if (Directory.Exists(full)) dirs.Add(full);
                }
            }
        }
        catch { }
        return dirs.ToArray();
    }

    internal static string[] FindFirefoxCacheDirs(string profilesDir)
    {
        var dirs = new List<string>();
        if (!Directory.Exists(profilesDir)) return [];
        try
        {
            foreach (var profile in Directory.EnumerateDirectories(profilesDir))
            {
                var c = Path.Combine(profile, "cache2");
                if (Directory.Exists(c)) dirs.Add(c);
            }
        }
        catch { }
        return dirs.ToArray();
    }
}
