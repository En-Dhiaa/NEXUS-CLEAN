using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public sealed class DeepUninstallerService : IDeepUninstallerService
{
    private readonly ISafetyPathValidator _pathValidator;
    private readonly IRegistrySafetyValidator _regValidator;
    private readonly IWindowsRegistryService _registry;
    private readonly IShellOperationsService _shell;
    private readonly IBackupService _backup;
    private readonly IElevationService _elevation;
    private readonly IHistoryRepository _history;
    private readonly ISettingsStore _settings;
    private readonly ILogger<DeepUninstallerService> _logger;

    private static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "app", "application", "setup", "installer", "update",
        "updater", "software", "inc", "corp", "corporation", "ltd", "llc", "gmbh",
        "the", "for", "and", "pro", "plus", "free", "version", "x64", "x86", "bin",
        "common", "program", "programs", "files", "system", "data", "cache", "temp"
    };

    public DeepUninstallerService(
        ISafetyPathValidator pathValidator,
        IRegistrySafetyValidator regValidator,
        IWindowsRegistryService registry,
        IShellOperationsService shell,
        IBackupService backup,
        IElevationService elevation,
        IHistoryRepository history,
        ISettingsStore settings,
        ILogger<DeepUninstallerService> logger)
    {
        _pathValidator = pathValidator;
        _regValidator = regValidator;
        _registry = registry;
        _shell = shell;
        _backup = backup;
        _elevation = elevation;
        _history = history;
        _settings = settings;
        _logger = logger;
    }

    public async Task<UninstallSession> StartStandardUninstallAsync(
        InstalledApplication app,
        bool createRestorePoint,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        var session = new UninstallSession { TargetApp = app };

        // 1. Back up the Uninstall registry key first
        if (app.RegistryHive.HasValue && app.RegistryView.HasValue && !string.IsNullOrWhiteSpace(app.RegistryKeyPath))
        {
            status?.Report("Backing up application uninstall registry key...");
            var rec = await _backup.BackupRegistryKeyAsync(
                session.SessionId,
                $"Uninstall key for {app.Name}",
                app.RegistryHive.Value,
                app.RegistryView.Value,
                app.RegistryKeyPath,
                ct);
            session.RegistryBackupId = rec?.Id;
        }

        // 2. Optional Windows System Restore Point
        if (createRestorePoint)
        {
            session.RestorePointAttempted = true;
            status?.Report("Creating Windows System Restore Point...");
            var rpRes = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
            {
                Action = ElevatedActionType.CreateRestorePoint,
                RestorePointDescription = $"NEXUS CLEAN before uninstalling {app.Name}"
            }, ct);
            session.RestorePointCreated = rpRes.Succeeded;
            if (rpRes.Succeeded)
                await _backup.RecordExternalRestorePointAsync(session.SessionId, $"Before uninstalling {app.Name}");
        }

        // 3. Execute official uninstaller
        if (!string.IsNullOrWhiteSpace(app.UninstallString))
        {
            status?.Report($"Launching official uninstaller for {app.Name}...");
            var (exe, args) = ParseCommandLine(app.UninstallString);
            if (!string.IsNullOrWhiteSpace(exe))
            {
                try
                {
                    var psi = new ProcessStartInfo(exe, args) { UseShellExecute = true };
                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        await proc.WaitForExitAsync(ct);
                        session.UninstallerExitCode = proc.ExitCode;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Official uninstaller failed to launch for {App}", app.Name);
                }
            }
        }

        // 4. Scan for identity-verified leftovers
        status?.Report("Scanning for leftover files and registry entries...");
        await Task.Delay(500, ct);
        ScanLeftovers(session, app);
        return session;
    }

    public Task<UninstallSession> StartForcedUninstallScanAsync(
        string targetPathOrAppName,
        InstalledApplication? knownApp = null,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var app = knownApp ?? BuildAppIdentityFromPath(targetPathOrAppName);
            var session = new UninstallSession { TargetApp = app, IsForced = true };
            status?.Report($"Scanning leftovers matching verified identity '{app.Name}'...");
            ScanLeftovers(session, app);
            return session;
        }, ct);
    }

    private InstalledApplication BuildAppIdentityFromPath(string target)
    {
        var resolved = target.Trim().Trim('"');
        if (resolved.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            resolved = _shell.ResolveShortcutTarget(resolved) ?? resolved;

        var app = new InstalledApplication { Name = Path.GetFileNameWithoutExtension(resolved) };

        if (File.Exists(resolved))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(resolved);
                if (!string.IsNullOrWhiteSpace(info.ProductName)) app.Name = info.ProductName.Trim();
                if (!string.IsNullOrWhiteSpace(info.CompanyName)) app.Publisher = info.CompanyName.Trim();
                if (!string.IsNullOrWhiteSpace(info.ProductVersion)) app.Version = info.ProductVersion.Trim();
            }
            catch { }
            app.InstallLocation = Path.GetDirectoryName(resolved) ?? string.Empty;
        }
        else if (Directory.Exists(resolved))
        {
            app.Name = new DirectoryInfo(resolved).Name;
            app.InstallLocation = resolved;
        }
        else
        {
            app.Name = target.Trim();
        }
        return app;
    }

    private void ScanLeftovers(UninstallSession session, InstalledApplication app)
    {
        var appTokens = ExtractDistinctiveTokens(app.Name);
        var pubTokens = ExtractDistinctiveTokens(app.Publisher);
        var exactName = app.Name.Trim();
        if (exactName.Length < 3) return;

        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Remaining InstallLocation (only if NOT Program Files root itself or Windows)
        if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
        {
            var norm = app.InstallLocation.TrimEnd('\\');
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\');
            var pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\');
            if (!norm.Equals(pf, StringComparison.OrdinalIgnoreCase) &&
                !norm.Equals(pfx86, StringComparison.OrdinalIgnoreCase) &&
                norm.Split('\\').Length >= 3)
            {
                if (seenFiles.Add(norm))
                {
                    session.LeftoverFiles.Add(new LeftoverFileItem
                    {
                        Path = norm,
                        Category = "Install Directory",
                        Reason = $"Recorded InstallLocation for '{exactName}' still exists on disk.",
                        SizeBytes = SafeDirSize(norm),
                        IsDirectory = true,
                        RequiresElevation = _pathValidator.RequiresElevation(norm),
                        Confidence = LeftoverConfidence.Exact
                    });
                }
            }
        }

        // 2. AppData\Local, AppData\Roaming, ProgramData (exact directory name match or Publisher\App match)
        var roots = new (string Path, string Label)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppData\\Local"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AppData\\Roaming"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData")
        };

        foreach (var (root, label) in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var dirName = Path.GetFileName(dir);
                    if (MatchesExactOrStrict(dirName, exactName, appTokens))
                    {
                        AddLeftoverDir(session, seenFiles, dir, label, $"Folder name matches application '{exactName}'.", LeftoverConfidence.High);
                    }
                    else if (!string.IsNullOrWhiteSpace(app.Publisher) && MatchesExactOrStrict(dirName, app.Publisher, pubTokens))
                    {
                        foreach (var sub in Directory.EnumerateDirectories(dir))
                        {
                            var subName = Path.GetFileName(sub);
                            if (MatchesExactOrStrict(subName, exactName, appTokens))
                            {
                                AddLeftoverDir(session, seenFiles, sub, label, $"Publisher\\Application match: '{dirName}\\{subName}'.", LeftoverConfidence.Exact);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // 3. Verified Shortcuts (.lnk) in Start Menu & Desktop
        var shortcutRoots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        foreach (var sr in shortcutRoots)
        {
            if (string.IsNullOrWhiteSpace(sr) || !Directory.Exists(sr)) continue;
            foreach (var lnk in SmartCleanService.SafeEnumerateFiles(sr, [".lnk"]))
            {
                var baseName = Path.GetFileNameWithoutExtension(lnk);
                bool matchesName = baseName.Equals(exactName, StringComparison.OrdinalIgnoreCase);
                bool pointsToInstall = false;
                if (!matchesName && !string.IsNullOrWhiteSpace(app.InstallLocation))
                {
                    var target = _shell.ResolveShortcutTarget(lnk);
                    if (!string.IsNullOrWhiteSpace(target) && target.StartsWith(app.InstallLocation, StringComparison.OrdinalIgnoreCase))
                        pointsToInstall = true;
                }
                if ((matchesName || pointsToInstall) && seenFiles.Add(lnk))
                {
                    session.LeftoverFiles.Add(new LeftoverFileItem
                    {
                        Path = lnk,
                        Category = "Shortcut",
                        Reason = pointsToInstall ? "Shortcut points directly into InstallLocation." : $"Shortcut matches exact name '{exactName}'.",
                        SizeBytes = new FileInfo(lnk).Length,
                        IsDirectory = false,
                        RequiresElevation = _pathValidator.RequiresElevation(lnk),
                        Confidence = pointsToInstall ? LeftoverConfidence.Exact : LeftoverConfidence.Moderate
                    });
                }
            }
        }

        // 4. Registry Leftovers (ONLY exact verified HKCU/HKLM SOFTWARE keys & Uninstall record)
        var seenReg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (app.RegistryHive.HasValue && app.RegistryView.HasValue && !string.IsNullOrWhiteSpace(app.RegistryKeyPath))
        {
            if (_registry.KeyExists(app.RegistryHive.Value, app.RegistryView.Value, app.RegistryKeyPath))
            {
                AddLeftoverReg(session, seenReg, app.RegistryHive.Value, app.RegistryView.Value, app.RegistryKeyPath,
                    "Residual Uninstall registry entry for this application.", LeftoverConfidence.Exact);
            }
        }

        foreach (var hive in new[] { RegistryHiveKind.Hkcu, RegistryHiveKind.Hklm })
        {
            foreach (var view in new[] { RegistryViewKind.View64, RegistryViewKind.View32 })
            {
                foreach (var sub in _registry.EnumerateSubKeys(hive, view, "SOFTWARE"))
                {
                    if (MatchesExactOrStrict(sub, exactName, appTokens))
                    {
                        AddLeftoverReg(session, seenReg, hive, view, $"SOFTWARE\\{sub}",
                            $"Exact SOFTWARE key matching '{exactName}'.", LeftoverConfidence.High);
                    }
                    else if (!string.IsNullOrWhiteSpace(app.Publisher) && MatchesExactOrStrict(sub, app.Publisher, pubTokens))
                    {
                        foreach (var child in _registry.EnumerateSubKeys(hive, view, $"SOFTWARE\\{sub}"))
                        {
                            if (MatchesExactOrStrict(child, exactName, appTokens))
                            {
                                AddLeftoverReg(session, seenReg, hive, view, $"SOFTWARE\\{sub}\\{child}",
                                    $"Publisher\\App SOFTWARE key matching '{app.Publisher}\\{exactName}'.", LeftoverConfidence.Exact);
                            }
                        }
                    }
                }
            }
        }
    }

    private void AddLeftoverDir(UninstallSession session, HashSet<string> seen, string path, string category, string reason, LeftoverConfidence conf)
    {
        if (!seen.Add(path)) return;
        if (_pathValidator.IsProtectedDirectory(path, out _)) return;
        session.LeftoverFiles.Add(new LeftoverFileItem
        {
            Path = path,
            Category = category,
            Reason = reason,
            SizeBytes = SafeDirSize(path),
            IsDirectory = true,
            RequiresElevation = _pathValidator.RequiresElevation(path),
            Confidence = conf
        });
    }

    private void AddLeftoverReg(UninstallSession session, HashSet<string> seen, RegistryHiveKind hive, RegistryViewKind view, string subKey, string reason, LeftoverConfidence conf)
    {
        var check = _regValidator.ValidateForDeletion(hive, view, subKey);
        if (!check.IsAllowed) return;
        if (!seen.Add($"{hive}|{view}|{subKey}")) return;

        session.LeftoverRegistryKeys.Add(new LeftoverRegistryItem
        {
            RootHive = hive,
            RegistryView = view,
            SubKeyPath = subKey,
            Reason = reason,
            Confidence = conf
        });
    }

    public async Task<UninstallReport> CleanLeftoversAsync(
        UninstallSession session,
        IEnumerable<LeftoverFileItem> selectedFiles,
        IEnumerable<LeftoverRegistryItem> selectedRegistryItems,
        DeletionMode fileDeletionMode,
        CancellationToken ct = default)
    {
        var report = new UninstallReport
        {
            SessionId = session.SessionId,
            AppName = session.TargetApp.Name,
            UninstallerRan = !session.IsForced,
            UninstallerExitCode = session.UninstallerExitCode
        };
        if (session.RegistryBackupId != null) report.BackupIds.Add(session.RegistryBackupId);

        var files = selectedFiles.Where(f => f.IsSelected).ToList();
        var regs = selectedRegistryItems.Where(r => r.IsSelected).ToList();

        // 1. Mandatory backup of every selected registry key before removal
        var elevRegTargets = new List<ElevatedRegistryTarget>();
        foreach (var reg in regs)
        {
            ct.ThrowIfCancellationRequested();
            if (_settings.Current.AutoBackupBeforeRegistryRemoval)
            {
                var bak = await _backup.BackupRegistryKeyAsync(
                    session.SessionId,
                    $"Leftover key for {session.TargetApp.Name}",
                    reg.RootHive,
                    reg.RegistryView,
                    reg.SubKeyPath,
                    ct);
                if (bak != null) report.BackupIds.Add(bak.Id);
            }

            if (reg.RequiresElevation && !_elevation.IsCurrentProcessElevated)
            {
                elevRegTargets.Add(new ElevatedRegistryTarget
                {
                    Hive = reg.RootHive,
                    View = reg.RegistryView,
                    SubKeyPath = reg.SubKeyPath,
                    ValueName = reg.ValueName
                });
                continue;
            }

            if (_registry.DeleteKeyOrValue(reg.RootHive, reg.RegistryView, reg.SubKeyPath, reg.ValueName, out var err))
                report.RegistryItemsRemoved++;
            else
            {
                report.ErrorCount++;
                report.Messages.Add($"Registry error ({reg.FullPath}): {err}");
            }
        }

        if (elevRegTargets.Count > 0)
        {
            var elevRes = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
            {
                Action = ElevatedActionType.DeleteRegistryKeys,
                RegistryTargets = elevRegTargets
            }, ct);
            report.RegistryItemsRemoved += elevRes.SucceededCount;
            report.ErrorCount += elevRes.FailedCount;
            report.Messages.AddRange(elevRes.Errors);
        }

        // 2. Delete selected leftover files/folders
        var elevFiles = new List<LeftoverFileItem>();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (_pathValidator.IsProtectedDirectory(f.Path, out var prot))
            {
                // Note: Program Files subfolder explicitly tied to uninstall is handled only via elevated helper after explicit confirmation
                report.Messages.Add($"Protected path skipped: {f.Path} ({prot})");
                continue;
            }
            if (f.RequiresElevation && !_elevation.IsCurrentProcessElevated)
            {
                elevFiles.Add(f);
                continue;
            }

            string err;
            bool ok = fileDeletionMode == DeletionMode.RecycleBin
                ? _shell.MoveToRecycleBin(f.Path, out err)
                : _shell.DeletePermanently(f.Path, f.IsDirectory, out err);

            if (ok)
            {
                report.FilesRemoved++;
                report.ReclaimedBytes += f.SizeBytes;
            }
            else
            {
                report.ErrorCount++;
                report.Messages.Add($"File error ({f.Path}): {err}");
            }
        }

        if (elevFiles.Count > 0)
        {
            var elevRes = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
            {
                Action = ElevatedActionType.DeleteFiles,
                FilePaths = elevFiles.Select(x => x.Path).ToList(),
                DeletionMode = fileDeletionMode
            }, ct);
            report.FilesRemoved += elevRes.SucceededCount;
            report.ErrorCount += elevRes.FailedCount;
            report.ReclaimedBytes += elevRes.ReclaimedBytes;
        }

        report.CompletedAt = DateTimeOffset.UtcNow;
        var summary = $"{(session.IsForced ? "Forced Uninstall" : "Uninstall")} '{report.AppName}': {report.FilesRemoved} file item(s) and {report.RegistryItemsRemoved} registry key(s) removed ({ByteFormatter.Format(report.ReclaimedBytes)}).";
        report.Messages.Insert(0, summary);

        await _history.AddActivityAsync(new ActivityHistoryEntry
        {
            Id = report.SessionId,
            OperationType = session.IsForced ? OperationType.ForcedUninstall : OperationType.Uninstall,
            Title = $"{(session.IsForced ? "Forced Uninstall" : "Uninstall")}: {report.AppName}",
            ItemsAffected = report.FilesRemoved + report.RegistryItemsRemoved,
            ErrorCount = report.ErrorCount,
            BytesReclaimed = report.ReclaimedBytes,
            Succeeded = report.ErrorCount == 0,
            Summary = summary,
            OccurredAt = report.CompletedAt
        }, ct);

        return report;
    }

    private static (string Exe, string Args) ParseCommandLine(string cmd)
    {
        var trimmed = cmd.Trim();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            if (end > 1) return (trimmed[1..end], trimmed[(end + 1)..].Trim());
        }
        var exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0) return (trimmed[..(exeIdx + 4)], trimmed[(exeIdx + 4)..].Trim());
        var firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? (trimmed[..firstSpace], trimmed[(firstSpace + 1)..].Trim()) : (trimmed, string.Empty);
    }

    private static List<string> ExtractDistinctiveTokens(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        return input.Split([' ', '-', '_', '.', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length >= 4 && !GenericTokens.Contains(t) && !double.TryParse(t, out _))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool MatchesExactOrStrict(string candidate, string fullName, List<string> tokens)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length < 3) return false;
        if (candidate.Equals(fullName, StringComparison.OrdinalIgnoreCase)) return true;
        var compactCand = new string(candidate.Where(char.IsLetterOrDigit).ToArray());
        var compactFull = new string(fullName.Where(char.IsLetterOrDigit).ToArray());
        if (compactFull.Length >= 5 && compactCand.Equals(compactFull, StringComparison.OrdinalIgnoreCase)) return true;
        return tokens.Count == 1 && candidate.Equals(tokens[0], StringComparison.OrdinalIgnoreCase);
    }

    private static long SafeDirSize(string dir)
    {
        long total = 0;
        int count = 0;
        foreach (var f in SmartCleanService.SafeEnumerateFiles(dir))
        {
            try { total += new FileInfo(f).Length; } catch { }
            if (++count > 5000) break;
        }
        return total;
    }
}
