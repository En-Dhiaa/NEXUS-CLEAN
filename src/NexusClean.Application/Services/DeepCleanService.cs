using Microsoft.Extensions.Logging;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class DeepCleanService : IDeepCleanService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IElevationService _elevation;
    private readonly ISettingsStore _settings;
    private readonly IHistoryRepository _history;
    private readonly ILogger<DeepCleanService> _logger;

    public DeepCleanService(
        ISafetyPathValidator pathValidator,
        IShellOperationsService shell,
        IElevationService elevation,
        ISettingsStore settings,
        IHistoryRepository history,
        ILogger<DeepCleanService> logger)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _elevation = elevation;
        _settings = settings;
        _history = history;
        _logger = logger;
    }

    public async Task<List<CleanCategoryResult>> ScanAsync(
        IEnumerable<string>? extraFolders = null,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var exclusions = _settings.Current.ExcludedDirectories;

        var defs = new List<(CleanCategoryType Type, string Name, string[] Dirs, string[]? Exts, RiskLevel Risk, bool Elev, bool DefaultSel)>
        {
            (CleanCategoryType.ShaderCache, "DirectX & GPU Shader Caches",
                [Path.Combine(local, "D3DSCache"), Path.Combine(local, @"NVIDIA\DXCache"), Path.Combine(local, @"AMD\DxCache")],
                null, RiskLevel.Safe, false, true),
            (CleanCategoryType.StoreAppCache, "Microsoft Store App Caches",
                FindPackageTempCaches(Path.Combine(local, "Packages")),
                null, RiskLevel.Safe, false, true),
            (CleanCategoryType.BrowserServiceWorkers, "Browser Service Worker & GPU Caches",
                SmartCleanService.FindBrowserSubDirs(Path.Combine(local, @"Google\Chrome\User Data"), ["Service Worker\\CacheStorage"])
                    .Concat(SmartCleanService.FindBrowserSubDirs(Path.Combine(local, @"Microsoft\Edge\User Data"), ["Service Worker\\CacheStorage"]))
                    .ToArray(),
                null, RiskLevel.Caution, false, false),
            (CleanCategoryType.UpgradeLogs, "Windows Setup & Panther Logs",
                [Path.Combine(winDir, "Panther")],
                [".log", ".tmp"], RiskLevel.Caution, true, false),
            (CleanCategoryType.PrefetchCache, "Stale Windows Prefetch (>30 days)",
                [Path.Combine(winDir, "Prefetch")],
                [".pf"], RiskLevel.Caution, true, false)
        };

        if (extraFolders != null)
        {
            var validExtra = extraFolders.Where(Directory.Exists).ToArray();
            if (validExtra.Length > 0)
                defs.Add((CleanCategoryType.CustomJunkFiles, "Custom Folder Junk Patterns (.tmp/.bak/.old/.dmp)", validExtra, [".tmp", ".bak", ".old", ".dmp"], RiskLevel.Caution, false, false));
        }

        var results = new List<CleanCategoryResult>();
        int idx = 0;

        foreach (var d in defs)
        {
            ct.ThrowIfCancellationRequested();
            idx++;
            var cat = new CleanCategoryResult
            {
                Category = d.Type,
                DisplayName = d.Name,
                GroupKey = "Deep",
                Risk = d.Risk,
                RequiresElevation = d.Elev,
                IsSelected = d.DefaultSel
            };

            await Task.Run(() =>
            {
                bool foundDir = false;
                var cutoff = d.Type == CleanCategoryType.PrefetchCache
                    ? DateTime.UtcNow.AddDays(-30)
                    : DateTime.UtcNow.AddHours(-Math.Max(0, _settings.Current.MinFileAgeHours));

                foreach (var dir in d.Dirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    foundDir = true;
                    foreach (var f in SmartCleanService.SafeEnumerateFiles(dir, d.Exts))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var fi = new FileInfo(f);
                            if (fi.LastWriteTimeUtc > cutoff && d.Type != CleanCategoryType.ShaderCache) continue;
                            var v = _pathValidator.ValidateJunkDeletion(f, exclusions);
                            if (!v.IsAllowed) continue;

                            cat.Items.Add(new ScanItem
                            {
                                Path = v.CanonicalPath,
                                FileName = fi.Name,
                                SizeBytes = fi.Length,
                                LastModifiedUtc = fi.LastWriteTimeUtc,
                                Category = d.Type,
                                RequiresElevation = d.Elev || v.RequiresElevation
                            });
                            cat.FileCount++;
                            cat.TotalBytes += fi.Length;
                        }
                        catch { }
                    }
                }
                if (!foundDir) { cat.IsAvailable = false; cat.StatusNote = "Directory not present on this system"; }
                else if (cat.FileCount == 0) cat.StatusNote = "Clean";
            }, ct);

            progress?.Report(new ScanProgress
            {
                CurrentCategory = d.Name,
                ItemsScanned = results.Sum(r => r.FileCount) + cat.FileCount,
                BytesDetected = results.Sum(r => r.TotalBytes) + cat.TotalBytes,
                PercentComplete = idx * 100.0 / defs.Count,
                Stage = "Deep Scanning"
            });
            results.Add(cat);
        }

        return results;
    }

    public async Task<CleanExecutionResult> CleanAsync(
        IEnumerable<CleanCategoryResult> selectedCategories,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var result = new CleanExecutionResult { OperationType = OperationType.DeepClean };
        var elevated = new List<ScanItem>();
        var items = selectedCategories.Where(c => c.IsSelected).SelectMany(c => c.Items).ToList();
        var total = Math.Max(1, items.Count);
        int i = 0;

        foreach (var item in items)
        {
            if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
            i++;
            var v = _pathValidator.ValidateJunkDeletion(item.Path, _settings.Current.ExcludedDirectories);
            if (!v.IsAllowed) { result.SkippedCount++; continue; }
            if (_shell.IsFileInUse(v.CanonicalPath)) { result.SkippedCount++; continue; }
            if (item.RequiresElevation && !_elevation.IsCurrentProcessElevated)
            {
                elevated.Add(item);
                continue;
            }
            if (_shell.DeletePermanently(v.CanonicalPath, false, out var err))
            {
                result.DeletedCount++;
                result.ReclaimedBytes += item.SizeBytes;
            }
            else
            {
                result.ErrorCount++;
                result.Errors.Add(new CleanItemError { Path = item.Path, Reason = err });
            }
            progress?.Report(new ScanProgress { CurrentPath = item.Path, PercentComplete = i * 100.0 / total, BytesDetected = result.ReclaimedBytes, Stage = "Deep Cleaning" });
        }

        if (elevated.Count > 0 && !result.WasCancelled)
        {
            var elevRes = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
            {
                Action = ElevatedActionType.DeleteFiles,
                FilePaths = elevated.Select(e => e.Path).ToList(),
                DeletionMode = DeletionMode.Permanent
            }, ct);
            result.DeletedCount += elevRes.SucceededCount;
            result.ErrorCount += elevRes.FailedCount;
            result.ReclaimedBytes += elevRes.ReclaimedBytes;
        }

        result.CompletedAt = DateTimeOffset.UtcNow;
        result.Summary = $"Deep Clean removed {result.DeletedCount:N0} item(s), reclaimed {ByteFormatter.Format(result.ReclaimedBytes)}, skipped {result.SkippedCount:N0}.";
        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = result.OperationId,
            OperationType = OperationType.DeepClean,
            Title = "Deep Clean",
            ItemsAffected = result.DeletedCount,
            ItemsSkipped = result.SkippedCount,
            ErrorCount = result.ErrorCount,
            BytesReclaimed = result.ReclaimedBytes,
            Succeeded = !result.WasCancelled && result.ErrorCount == 0,
            Summary = result.Summary,
            OccurredAt = result.CompletedAt
        }, ct);
        _logger.LogInformation("{Summary}", result.Summary);
        return result;
    }

    private static string[] FindPackageTempCaches(string packagesRoot)
    {
        var dirs = new List<string>();
        if (!Directory.Exists(packagesRoot)) return [];
        try
        {
            foreach (var pkg in Directory.EnumerateDirectories(packagesRoot))
            {
                var tmp = Path.Combine(pkg, @"LocalCache\Local");
                if (Directory.Exists(tmp)) dirs.Add(tmp);
                var acTmp = Path.Combine(pkg, @"AC\Temp");
                if (Directory.Exists(acTmp)) dirs.Add(acTmp);
            }
        }
        catch { }
        return dirs.ToArray();
    }
}
