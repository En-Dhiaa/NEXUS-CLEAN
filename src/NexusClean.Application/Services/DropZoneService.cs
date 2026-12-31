using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class DropZoneService : IDropZoneService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IShellOperationsService _shell;
    private readonly IHistoryRepository _history;

    public DropZoneService(
        ISafetyPathValidator pathValidator,
        IShellOperationsService shell,
        IHistoryRepository history)
    {
        _pathValidator = pathValidator;
        _shell = shell;
        _history = history;
    }

    public Task<List<DropZoneItem>> InspectPathsAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<DropZoneItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in paths)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(raw) || !seen.Add(raw)) continue;

                var isDir = Directory.Exists(raw);
                var isFile = File.Exists(raw);
                if (!isDir && !isFile) continue;

                var check = _pathValidator.ValidateExplicitDeletion(raw);
                var isShortcut = !isDir && raw.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
                var shortcutTarget = isShortcut ? _shell.ResolveShortcutTarget(raw) ?? string.Empty : string.Empty;

                long size = 0;
                if (!check.IsReparsePoint)
                {
                    size = isDir ? CalculateDirSize(raw, ct) : new FileInfo(raw).Length;
                }

                items.Add(new DropZoneItem
                {
                    Path = raw,
                    Name = isDir ? new DirectoryInfo(raw).Name : Path.GetFileName(raw),
                    ItemType = isShortcut ? "Shortcut (.lnk)" : isDir ? "Folder" : "File",
                    ResolvedShortcutTarget = shortcutTarget,
                    SizeBytes = size,
                    IsDirectory = isDir,
                    IsProtected = !check.IsAllowed,
                    IsReparsePoint = check.IsReparsePoint,
                    RequiresElevation = check.RequiresElevation,
                    ProtectionReason = check.Reason,
                    IsSelected = check.IsAllowed
                });
            }

            return items;
        }, ct);
    }

    public async Task<DropZoneResult> ExecuteDeletionAsync(
        IEnumerable<DropZoneItem> items,
        DeletionMode mode,
        int secureErasePasses = 1,
        IProgress<ScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var result = new DropZoneResult { Mode = mode };
        var list = items.Where(i => i.IsSelected).ToList();
        int idx = 0;

        foreach (var item in list)
        {
            if (ct.IsCancellationRequested) break;
            idx++;

            var check = _pathValidator.ValidateExplicitDeletion(item.Path);
            if (!check.IsAllowed)
            {
                result.SkippedProtectedCount++;
                result.Details.Add($"Blocked protected item: {item.Path} ({check.Reason})");
                continue;
            }

            progress?.Report(new ScanProgress
            {
                Stage = $"Deleting ({mode})",
                CurrentPath = item.Path,
                PercentComplete = idx * 100.0 / Math.Max(1, list.Count)
            });

            string err;
            bool ok;
            if (mode == DeletionMode.RecycleBin)
            {
                ok = _shell.MoveToRecycleBin(check.CanonicalPath, out err);
            }
            else if (mode == DeletionMode.SecureErase)
            {
                if (item.IsDirectory)
                    ok = SecureEraseDirectory(check.CanonicalPath, secureErasePasses, out err);
                else
                    ok = _shell.SecureEraseFile(check.CanonicalPath, secureErasePasses, out err);
            }
            else
            {
                ok = _shell.DeletePermanently(check.CanonicalPath, item.IsDirectory, out err);
            }

            if (ok)
            {
                result.DeletedCount++;
                result.ReclaimedBytes += item.SizeBytes;
                result.Details.Add($"Deleted ({mode}): {item.Path} ({ByteFormatter.Format(item.SizeBytes)})");
            }
            else
            {
                result.ErrorCount++;
                result.Errors.Add(new CleanItemError { Path = item.Path, Reason = err });
                result.Details.Add($"Failed: {item.Path} — {err}");
            }
        }

        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            OperationType = OperationType.DropZoneDelete,
            Title = $"Drop Zone ({mode})",
            ItemsAffected = result.DeletedCount,
            ItemsSkipped = result.SkippedProtectedCount,
            ErrorCount = result.ErrorCount,
            BytesReclaimed = result.ReclaimedBytes,
            Succeeded = result.ErrorCount == 0,
            Summary = $"Deleted {result.DeletedCount} item(s) via {mode}, reclaimed {ByteFormatter.Format(result.ReclaimedBytes)}, blocked {result.SkippedProtectedCount}."
        }, ct);

        return result;
    }

    private bool SecureEraseDirectory(string dirPath, int passes, out string error)
    {
        error = string.Empty;
        try
        {
            var files = SmartCleanService.SafeEnumerateFiles(dirPath).ToList();
            foreach (var f in files)
            {
                if (!_shell.SecureEraseFile(f, passes, out error))
                    return false;
            }
            return _shell.DeletePermanently(dirPath, isDirectory: true, out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static long CalculateDirSize(string dir, CancellationToken ct)
    {
        long total = 0;
        int count = 0;
        foreach (var f in SmartCleanService.SafeEnumerateFiles(dir))
        {
            ct.ThrowIfCancellationRequested();
            try { total += new FileInfo(f).Length; } catch { }
            if (++count > 25000) break;
        }
        return total;
    }
}
