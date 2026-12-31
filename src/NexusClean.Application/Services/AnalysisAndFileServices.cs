using System.Diagnostics;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class DiskAnalyzerService : IDiskAnalyzerService
{
    public async Task<DiskAnalysisResult> AnalyzeAsync(
        string rootPath,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new DiskAnalysisResult { RootPath = rootPath };

        await Task.Run(() =>
        {
            if (!Directory.Exists(rootPath)) return;

            var extMap = new Dictionary<string, (int Count, long Bytes)>(StringComparer.OrdinalIgnoreCase);
            var largestFiles = new List<DiskNode>();
            var largestFolders = new List<DiskNode>();
            int totalFiles = 0;
            int totalFolders = 0;
            int errors = 0;

            DiskNode Walk(string path, int depth)
            {
                var node = new DiskNode
                {
                    Name = depth == 0 ? path : Path.GetFileName(path),
                    FullPath = path,
                    IsDirectory = true
                };

                if (ct.IsCancellationRequested) { result.WasCancelled = true; return node; }

                try
                {
                    if (depth > 0 && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        return node;
                }
                catch { errors++; return node; }

                // Files in current folder
                try
                {
                    foreach (var f in Directory.EnumerateFiles(path))
                    {
                        if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
                        try
                        {
                            var fi = new FileInfo(f);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                            node.SizeBytes += fi.Length;
                            node.FileCount++;
                            totalFiles++;

                            var ext = string.IsNullOrWhiteSpace(fi.Extension) ? "(no ext)" : fi.Extension.ToLowerInvariant();
                            if (extMap.TryGetValue(ext, out var cur))
                                extMap[ext] = (cur.Count + 1, cur.Bytes + fi.Length);
                            else
                                extMap[ext] = (1, fi.Length);

                            if (largestFiles.Count < 120 || fi.Length > largestFiles[^1].SizeBytes)
                            {
                                largestFiles.Add(new DiskNode
                                {
                                    Name = fi.Name,
                                    FullPath = fi.FullName,
                                    SizeBytes = fi.Length,
                                    FileCount = 1,
                                    IsDirectory = false,
                                    Extension = ext,
                                    LastModifiedUtc = fi.LastWriteTimeUtc
                                });
                                if (largestFiles.Count > 150)
                                    largestFiles = largestFiles.OrderByDescending(x => x.SizeBytes).Take(100).ToList();
                            }

                            if (totalFiles % 250 == 0)
                            {
                                progress?.Report(new ScanProgress
                                {
                                    Stage = "Analyzing disk structure",
                                    CurrentPath = path,
                                    ItemsScanned = totalFiles,
                                    BytesDetected = result.TotalAnalyzedBytes + node.SizeBytes,
                                    IsIndeterminate = true
                                });
                            }
                        }
                        catch { errors++; }
                    }
                }
                catch { errors++; }

                // Child folders
                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(path))
                    {
                        if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
                        totalFolders++;
                        var child = Walk(sub, depth + 1);
                        node.SizeBytes += child.SizeBytes;
                        node.FileCount += child.FileCount;
                        node.FolderCount += child.FolderCount + 1;

                        // Keep tree depth bounded in memory for crisp TreeMap navigation
                        if (depth < 3)
                            node.Children.Add(child);
                    }
                }
                catch { errors++; }

                if (node.SizeBytes > 0)
                {
                    foreach (var c in node.Children)
                        c.PercentageOfParent = Math.Round(c.SizeBytes * 100.0 / node.SizeBytes, 1);
                    node.Children = node.Children.OrderByDescending(c => c.SizeBytes).ToList();
                }

                if (depth >= 1 && depth <= 3 && node.SizeBytes > 0)
                    largestFolders.Add(node);

                return node;
            }

            var rootNode = Walk(rootPath, 0);
            result.RootNode = rootNode;
            result.TotalAnalyzedBytes = rootNode.SizeBytes;
            result.TotalFiles = totalFiles;
            result.TotalFolders = totalFolders;
            result.AccessErrors = errors;
            result.LargestFiles = largestFiles.OrderByDescending(x => x.SizeBytes).Take(100).ToList();
            result.LargestFolders = largestFolders.OrderByDescending(x => x.SizeBytes).Take(60).ToList();
            result.Extensions = extMap
                .Select(kv => new ExtensionStat
                {
                    Extension = kv.Key,
                    FileCount = kv.Value.Count,
                    TotalBytes = kv.Value.Bytes,
                    Percentage = rootNode.SizeBytes > 0 ? Math.Round(kv.Value.Bytes * 100.0 / rootNode.SizeBytes, 1) : 0
                })
                .OrderByDescending(e => e.TotalBytes)
                .Take(20)
                .ToList();
        }, ct);

        sw.Stop();
        result.Elapsed = sw.Elapsed;
        return result;
    }
}

public sealed class LargeFilesService : ILargeFilesService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IHistoryRepository _history;

    public LargeFilesService(ISafetyPathValidator pathValidator, IShellOperationsService shell, IHistoryRepository history)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _history = history;
    }

    public Task<List<LargeFileItem>> ScanAsync(IEnumerable<string> rootPaths, long minSizeBytes, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<LargeFileItem>();
            int scanned = 0;
            foreach (var root in rootPaths.Where(Directory.Exists))
            {
                foreach (var file in SmartCleanService.SafeEnumerateFiles(root))
                {
                    ct.ThrowIfCancellationRequested();
                    scanned++;
                    try
                    {
                        var fi = new FileInfo(file);
                        if (fi.Length < minSizeBytes) continue;
                        if (_pathValidator.IsProtectedDirectory(fi.FullName, out _)) continue;
                        items.Add(new LargeFileItem
                        {
                            FileName = fi.Name,
                            FullPath = fi.FullName,
                            DirectoryPath = fi.DirectoryName ?? string.Empty,
                            Extension = fi.Extension.ToLowerInvariant(),
                            SizeBytes = fi.Length,
                            LastModifiedUtc = fi.LastWriteTimeUtc
                        });
                    }
                    catch { }

                    if (scanned % 200 == 0)
                        progress?.Report(new ScanProgress { Stage = "Scanning large files", CurrentPath = file, ItemsScanned = scanned, BytesDetected = items.Sum(i => i.SizeBytes), IsIndeterminate = true });
                }
            }
            return items.OrderByDescending(i => i.SizeBytes).Take(500).ToList();
        }, ct);
    }

    public async Task<CleanExecutionResult> DeleteAsync(IEnumerable<LargeFileItem> items, DeletionMode mode, CancellationToken ct = default)
    {
        var res = new CleanExecutionResult { OperationType = OperationType.LargeFilesDelete };
        foreach (var item in items.Where(i => i.IsSelected))
        {
            if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
            var check = _pathValidator.ValidateExplicitDeletion(item.FullPath);
            if (!check.IsAllowed) { res.SkippedCount++; continue; }

            string err;
            bool ok = mode == DeletionMode.RecycleBin
                ? _shell.MoveToRecycleBin(check.CanonicalPath, out err)
                : _shell.DeletePermanently(check.CanonicalPath, false, out err);

            if (ok) { res.DeletedCount++; res.ReclaimedBytes += item.SizeBytes; }
            else { res.ErrorCount++; res.Errors.Add(new CleanItemError { Path = item.FullPath, Reason = err }); }
        }
        res.CompletedAt = DateTimeOffset.UtcNow;
        res.Summary = $"Deleted {res.DeletedCount} large file(s), reclaimed {ByteFormatter.Format(res.ReclaimedBytes)}.";
        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = res.OperationId,
            OperationType = OperationType.LargeFilesDelete,
            Title = "Large Files Cleanup",
            ItemsAffected = res.DeletedCount,
            BytesReclaimed = res.ReclaimedBytes,
            ErrorCount = res.ErrorCount,
            Succeeded = res.ErrorCount == 0,
            Summary = res.Summary
        }, ct);
        return res;
    }
}

public sealed class EmptyFoldersService : IEmptyFoldersService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IHistoryRepository _history;

    public EmptyFoldersService(ISafetyPathValidator pathValidator, IShellOperationsService shell, IHistoryRepository history)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _history = history;
    }

    public Task<List<EmptyFolderItem>> ScanAsync(IEnumerable<string> rootPaths, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var results = new List<EmptyFolderItem>();
            int scanned = 0;

            void Walk(string dir, int depth)
            {
                ct.ThrowIfCancellationRequested();
                if (depth > 0 && _pathValidator.IsProtectedDirectory(dir, out _)) return;
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
                    var entries = Directory.GetFileSystemEntries(dir);
                    scanned++;
                    if (scanned % 100 == 0)
                        progress?.Report(new ScanProgress { Stage = "Scanning empty folders", CurrentPath = dir, ItemsScanned = scanned, IsIndeterminate = true });

                    if (entries.Length == 0 && depth > 0)
                    {
                        var di = new DirectoryInfo(dir);
                        results.Add(new EmptyFolderItem
                        {
                            FullPath = di.FullName,
                            Name = di.Name,
                            ParentPath = di.Parent?.FullName ?? string.Empty,
                            LastModifiedUtc = di.LastWriteTimeUtc,
                            Depth = depth
                        });
                        return;
                    }
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                        Walk(sub, depth + 1);
                }
                catch { }
            }

            foreach (var root in rootPaths.Where(Directory.Exists))
                Walk(root, 0);

            return results.OrderByDescending(r => r.Depth).ThenBy(r => r.FullPath).Take(1000).ToList();
        }, ct);
    }

    public async Task<CleanExecutionResult> DeleteAsync(IEnumerable<EmptyFolderItem> items, CancellationToken ct = default)
    {
        var res = new CleanExecutionResult { OperationType = OperationType.EmptyFoldersDelete };
        foreach (var item in items.Where(i => i.IsSelected).OrderByDescending(i => i.Depth))
        {
            if (ct.IsCancellationRequested) { res.WasCancelled = true; break; }
            var check = _pathValidator.ValidateJunkDeletion(item.FullPath);
            if (!check.IsAllowed) { res.SkippedCount++; continue; }
            try
            {
                if (Directory.Exists(check.CanonicalPath) && Directory.GetFileSystemEntries(check.CanonicalPath).Length == 0)
                {
                    if (_shell.DeletePermanently(check.CanonicalPath, true, out var err))
                        res.DeletedCount++;
                    else
                    {
                        res.ErrorCount++;
                        res.Errors.Add(new CleanItemError { Path = item.FullPath, Reason = err });
                    }
                }
            }
            catch { res.ErrorCount++; }
        }
        res.CompletedAt = DateTimeOffset.UtcNow;
        res.Summary = $"Removed {res.DeletedCount} empty folder(s).";
        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = res.OperationId,
            OperationType = OperationType.EmptyFoldersDelete,
            Title = "Empty Folders Cleanup",
            ItemsAffected = res.DeletedCount,
            ErrorCount = res.ErrorCount,
            Succeeded = res.ErrorCount == 0,
            Summary = res.Summary
        }, ct);
        return res;
    }
}
