using System.Diagnostics;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class DuplicateFinderService : IDuplicateFinderService
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico", ".tif", ".tiff" };

    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IHistoryRepository _history;
    private readonly AsyncPauseTokenSource _pause = new();

    public bool IsPaused => _pause.IsPaused;
    public void Pause() => _pause.Pause();
    public void Resume() => _pause.Resume();

    public DuplicateFinderService(
        ISafetyPathValidator pathValidator,
        IShellOperationsService shell,
        IHistoryRepository history)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _history = history;
    }

    public async Task<DuplicateScanResult> ScanAsync(
        DuplicateScanOptions options,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        _pause.Resume();
        var sw = Stopwatch.StartNew();
        var result = new DuplicateScanResult();

        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\');
        var pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\');

        var extFilter = options.IncludedExtensions
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.StartsWith('.') ? e.Trim() : "." + e.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Stage 1: Group files by exact size (streaming traversal)
        var sizeBuckets = new Dictionary<long, List<string>>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int scannedCount = 0;

        if (ct.IsCancellationRequested)
        {
            result.WasCancelled = true;
            sw.Stop();
            result.Elapsed = sw.Elapsed;
            return result;
        }

        await Task.Run(async () =>
        {
            foreach (var root in options.TargetPaths.Where(Directory.Exists))
            {
                var stack = new Stack<string>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    if (ct.IsCancellationRequested) { result.WasCancelled = true; return; }
                    if (_pause.IsPaused) await _pause.WaitWhilePausedAsync(ct);

                    var dir = stack.Pop();
                    var normDir = dir.TrimEnd('\\');

                    if (options.ExcludeSystemDirectories &&
                        (IsUnder(normDir, winDir) || normDir.Contains(@"\$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
                         normDir.Contains(@"\System Volume Information", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (options.ExcludeApplicationDirectories && (IsUnder(normDir, pf) || IsUnder(normDir, pfx86)))
                        continue;

                    if (_pathValidator.IsExcludedByUser(normDir, options.ExcludedPaths))
                        continue;

                    try
                    {
                        var dirAttrs = File.GetAttributes(dir);
                        if (options.IgnoreReparsePoints && (dirAttrs & FileAttributes.ReparsePoint) != 0)
                        {
                            result.ReparsePointsSkipped++;
                            continue;
                        }
                    }
                    catch { result.AccessErrors++; continue; }

                    IEnumerable<string> files;
                    try { files = Directory.EnumerateFiles(dir); }
                    catch { result.AccessErrors++; continue; }

                    foreach (var file in files)
                    {
                        if (ct.IsCancellationRequested) { result.WasCancelled = true; return; }
                        if (!seenPaths.Add(file)) continue;

                        try
                        {
                            var fi = new FileInfo(file);
                            if (options.IgnoreReparsePoints && (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                            {
                                result.ReparsePointsSkipped++;
                                continue;
                            }
                            if (fi.Length < Math.Max(1, options.MinFileSizeBytes)) continue;
                            if (options.MaxFileSizeBytes.HasValue && fi.Length > options.MaxFileSizeBytes.Value) continue;
                            if (extFilter.Count > 0 && !extFilter.Contains(fi.Extension)) continue;
                            if (options.ModifiedAfterUtc.HasValue && fi.LastWriteTimeUtc < options.ModifiedAfterUtc.Value.UtcDateTime) continue;
                            if (options.ModifiedBeforeUtc.HasValue && fi.LastWriteTimeUtc > options.ModifiedBeforeUtc.Value.UtcDateTime) continue;

                            if (!sizeBuckets.TryGetValue(fi.Length, out var list))
                            {
                                list = [];
                                sizeBuckets[fi.Length] = list;
                            }
                            list.Add(fi.FullName);
                            scannedCount++;

                            if (scannedCount % 100 == 0)
                            {
                                progress?.Report(new ScanProgress
                                {
                                    Stage = "Indexing by file size",
                                    CurrentPath = file,
                                    ItemsScanned = scannedCount,
                                    IsIndeterminate = true
                                });
                            }
                        }
                        catch { result.AccessErrors++; }
                    }

                    try
                    {
                        foreach (var sub in Directory.EnumerateDirectories(dir))
                        {
                            try
                            {
                                if (options.IgnoreReparsePoints && (File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                                {
                                    result.ReparsePointsSkipped++;
                                    continue;
                                }
                                stack.Push(sub);
                            }
                            catch { result.AccessErrors++; }
                        }
                    }
                    catch { result.AccessErrors++; }
                }
            }
        }, ct);

        result.TotalFilesScanned = scannedCount;
        if (result.WasCancelled) { sw.Stop(); result.Elapsed = sw.Elapsed; return result; }

        // Stage 2 & 3: Partial hash pre-filter -> Full SHA-256 hash confirmation
        var candidateBuckets = sizeBuckets.Where(kv => kv.Value.Count > 1).ToList();
        int doneBuckets = 0;

        foreach (var (size, paths) in candidateBuckets)
        {
            if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
            if (_pause.IsPaused) await _pause.WaitWhilePausedAsync(ct);

            doneBuckets++;
            progress?.Report(new ScanProgress
            {
                Stage = "Computing SHA-256 hashes",
                CurrentPath = paths[0],
                ItemsScanned = scannedCount,
                BytesDetected = result.TotalWastedBytes,
                PercentComplete = doneBuckets * 100.0 / Math.Max(1, candidateBuckets.Count)
            });

            // Partial hash pre-filter for files > 64KB
            var partialGroups = new List<List<string>>();
            if (size > 65536)
            {
                var pMap = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (var p in paths)
                {
                    try
                    {
                        var ph = await HashHelper.ComputePartialSha256Async(p, 4096, ct);
                        if (!pMap.TryGetValue(ph, out var pl)) { pl = []; pMap[ph] = pl; }
                        pl.Add(p);
                    }
                    catch { result.AccessErrors++; }
                }
                partialGroups.AddRange(pMap.Values.Where(v => v.Count > 1));
            }
            else
            {
                partialGroups.Add(paths);
            }

            foreach (var groupCandidates in partialGroups)
            {
                var fullMap = new Dictionary<string, List<DuplicateFileEntry>>(StringComparer.Ordinal);
                var seenIdentities = new HashSet<string>(StringComparer.Ordinal);

                foreach (var p in groupCandidates)
                {
                    if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
                    try
                    {
                        var identity = _shell.GetFileIdentity(p);
                        // Skip NTFS hard links pointing to the exact same underlying file record
                        if (!string.IsNullOrEmpty(identity) && !seenIdentities.Add(identity))
                        {
                            result.HardLinksSkipped++;
                            continue;
                        }

                        var hash = await HashHelper.ComputeSha256Async(p, ct);
                        var fi = new FileInfo(p);
                        var entry = new DuplicateFileEntry
                        {
                            FileName = fi.Name,
                            FullPath = fi.FullName,
                            DirectoryPath = fi.DirectoryName ?? string.Empty,
                            Extension = fi.Extension.ToLowerInvariant(),
                            SizeBytes = fi.Length,
                            CreatedUtc = fi.CreationTimeUtc,
                            ModifiedUtc = fi.LastWriteTimeUtc,
                            Sha256Hash = hash,
                            FileIdentity = identity,
                            IsImage = ImageExtensions.Contains(fi.Extension)
                        };

                        if (!fullMap.TryGetValue(hash, out var fl)) { fl = []; fullMap[hash] = fl; }
                        fl.Add(entry);
                    }
                    catch { result.AccessErrors++; }
                }

                foreach (var (hash, entries) in fullMap.Where(kv => kv.Value.Count > 1))
                {
                    var ordered = entries.OrderBy(e => e.CreatedUtc).ThenBy(e => e.FullPath.Length).ToList();
                    var group = new DuplicateGroup
                    {
                        Sha256Hash = hash,
                        FileSizeBytes = size,
                        Files = ordered
                    };
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        ordered[i].GroupId = group.GroupId;
                        ordered[i].IsOriginal = i == 0;
                        ordered[i].IsSelected = false; // Never auto-select destructively before user clicks Smart Select
                    }
                    result.Groups.Add(group);
                }
            }
        }

        result.Groups = result.Groups.OrderByDescending(g => g.WastedBytes).ToList();
        sw.Stop();
        result.Elapsed = sw.Elapsed;

        await _history.SetMetricAsync("last_duplicate_bytes", result.TotalWastedBytes.ToString(), ct);
        return result;
    }

    public async Task<CleanExecutionResult> DeleteSelectedAsync(
        IEnumerable<DuplicateGroup> groups,
        DeletionMode mode,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var result = new CleanExecutionResult { OperationType = OperationType.DuplicateDelete };
        var groupList = groups.ToList();
        var toDelete = new List<DuplicateFileEntry>();

        foreach (var g in groupList)
        {
            var selected = g.Files.Where(f => f.IsSelected).ToList();
            if (selected.Count == 0) continue;

            // Safety check: warn if user explicitly selected ALL copies in a group
            if (selected.Count >= g.Files.Count)
                result.Warnings.Add($"Group {g.GroupId}: all {g.Files.Count} copies were manually selected for removal.");

            toDelete.AddRange(selected);
        }

        int i = 0;
        foreach (var f in toDelete)
        {
            if (ct.IsCancellationRequested) { result.WasCancelled = true; break; }
            i++;
            var check = _pathValidator.ValidateExplicitDeletion(f.FullPath);
            if (!check.IsAllowed)
            {
                result.SkippedCount++;
                result.Errors.Add(new CleanItemError { Path = f.FullPath, Reason = check.Reason });
                continue;
            }

            string err;
            bool ok = mode switch
            {
                DeletionMode.RecycleBin => _shell.MoveToRecycleBin(check.CanonicalPath, out err),
                DeletionMode.SecureErase => _shell.SecureEraseFile(check.CanonicalPath, 1, out err),
                _ => _shell.DeletePermanently(check.CanonicalPath, false, out err)
            };

            if (ok)
            {
                result.DeletedCount++;
                result.ReclaimedBytes += f.SizeBytes;
                foreach (var g in groupList) g.Files.Remove(f);
            }
            else
            {
                result.ErrorCount++;
                result.Errors.Add(new CleanItemError { Path = f.FullPath, Reason = err });
            }

            progress?.Report(new ScanProgress
            {
                Stage = "Deleting selected duplicates",
                CurrentPath = f.FullPath,
                PercentComplete = i * 100.0 / Math.Max(1, toDelete.Count)
            });
        }

        result.CompletedAt = DateTimeOffset.UtcNow;
        result.Summary = $"Removed {result.DeletedCount:N0} duplicate file(s), reclaimed {ByteFormatter.Format(result.ReclaimedBytes)}.";
        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = result.OperationId,
            OperationType = OperationType.DuplicateDelete,
            Title = "Duplicate File Cleanup",
            ItemsAffected = result.DeletedCount,
            ItemsSkipped = result.SkippedCount,
            ErrorCount = result.ErrorCount,
            BytesReclaimed = result.ReclaimedBytes,
            Succeeded = !result.WasCancelled && result.ErrorCount == 0,
            Summary = result.Summary,
            OccurredAt = result.CompletedAt
        }, ct);

        return result;
    }

    public void SelectAllExceptOriginal(IEnumerable<DuplicateGroup> groups)
    {
        foreach (var g in groups)
        {
            if (g.Files.Count <= 1) continue;
            var keep = g.Files.FirstOrDefault(f => f.IsOriginal) ?? g.Files[0];
            foreach (var f in g.Files)
                f.IsSelected = !ReferenceEquals(f, keep);
        }
    }

    public void SmartSelect(IEnumerable<DuplicateGroup> groups)
    {
        foreach (var g in groups)
        {
            if (g.Files.Count <= 1) continue;
            // Keep oldest modified copy with shortest directory path (avoiding "Copy" / "Downloads" if possible)
            var keep = g.Files
                .OrderBy(f => f.FileName.Contains("copy", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(f => f.FullPath.Contains(@"\Downloads\", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(f => f.CreatedUtc)
                .ThenBy(f => f.FullPath.Length)
                .First();

            foreach (var f in g.Files)
            {
                f.IsOriginal = ReferenceEquals(f, keep);
                f.IsSelected = !ReferenceEquals(f, keep);
            }
        }
    }

    public void SelectByFolder(IEnumerable<DuplicateGroup> groups, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;
        var norm = folderPath.TrimEnd('\\');
        foreach (var g in groups)
        {
            var matches = g.Files.Where(f => IsUnder(f.FullPath, norm)).ToList();
            if (matches.Count == 0) continue;
            // Guard: NEVER auto-select all copies in a group
            int allowed = Math.Min(matches.Count, g.Files.Count - 1);
            for (int i = 0; i < allowed; i++) matches[i].IsSelected = true;
        }
    }

    public void SelectByExtension(IEnumerable<DuplicateGroup> groups, string extension)
    {
        var ext = extension.StartsWith('.') ? extension : "." + extension;
        foreach (var g in groups)
        {
            var matches = g.Files.Where(f => f.Extension.Equals(ext, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) continue;
            int allowed = Math.Min(matches.Count, g.Files.Count - 1);
            for (int i = 0; i < allowed; i++) matches[i].IsSelected = true;
        }
    }

    private static bool IsUnder(string candidate, string root)
        => candidate.Equals(root, StringComparison.OrdinalIgnoreCase) ||
           candidate.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
}
