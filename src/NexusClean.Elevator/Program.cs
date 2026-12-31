using System.Runtime.InteropServices;
using System.Text.Json;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;
using NexusClean.Windows.Native;
using NexusClean.Windows.Security;
using NexusClean.Windows.Services;

namespace NexusClean.Elevator;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 2 || !args[0].Equals("--job", StringComparison.OrdinalIgnoreCase))
            return 2;

        var jobPath = args[1];
        var resultPath = Path.ChangeExtension(jobPath, ".result.json");
        var result = new ElevatedJobResult();

        try
        {
            // Strict boundary: only execute job JSON files residing inside AppPaths.TempDir
            var canonicalJob = Path.GetFullPath(jobPath);
            var canonicalTemp = Path.GetFullPath(AppPaths.TempDir).TrimEnd('\\') + "\\";
            if (!canonicalJob.StartsWith(canonicalTemp, StringComparison.OrdinalIgnoreCase) || !File.Exists(canonicalJob))
            {
                result.Succeeded = false;
                result.Message = "Rejected invalid elevated job path.";
                WriteResult(resultPath, result);
                return 3;
            }

            var request = JsonSerializer.Deserialize<ElevatedJobRequest>(File.ReadAllText(canonicalJob));
            if (request == null)
            {
                result.Succeeded = false;
                result.Message = "Malformed job request JSON.";
                WriteResult(resultPath, result);
                return 4;
            }

            result.JobId = request.JobId;
            var pathValidator = new SafetyPathValidator();
            var regValidator = new RegistrySafetyValidator();
            var shell = new WindowsShellOperationsService();
            var registry = new WindowsRegistryService(regValidator);

            switch (request.Action)
            {
                case ElevatedActionType.DeleteFiles:
                    ExecuteDeleteFiles(request, result, pathValidator, shell);
                    break;
                case ElevatedActionType.DeleteRegistryKeys:
                    ExecuteDeleteRegistry(request, result, regValidator, registry);
                    break;
                case ElevatedActionType.ImportRegistryFile:
                    ExecuteImportRegistry(request, result, registry);
                    break;
                case ElevatedActionType.ToggleHklmStartup:
                    ExecuteToggleStartup(request, result, registry);
                    break;
                case ElevatedActionType.CreateRestorePoint:
                    ExecuteRestorePoint(request, result);
                    break;
                default:
                    result.Succeeded = false;
                    result.Message = $"Unsupported elevated action: {request.Action}";
                    break;
            }
        }
        catch (Exception ex)
        {
            result.Succeeded = false;
            result.Message = ex.Message;
            result.Errors.Add(ex.Message);
        }

        WriteResult(resultPath, result);
        return result.Succeeded ? 0 : 1;
    }

    private static void ExecuteDeleteFiles(ElevatedJobRequest req, ElevatedJobResult res, SafetyPathValidator validator, WindowsShellOperationsService shell)
    {
        foreach (var rawPath in req.FilePaths)
        {
            var check = validator.ValidateJunkDeletion(rawPath);
            if (!check.IsAllowed)
            {
                res.FailedCount++;
                res.Errors.Add($"Blocked '{rawPath}': {check.Reason}");
                continue;
            }

            bool isDir = Directory.Exists(check.CanonicalPath);
            long size = !isDir && File.Exists(check.CanonicalPath) ? new FileInfo(check.CanonicalPath).Length : 0;

            bool ok = req.DeletionMode == DeletionMode.RecycleBin
                ? shell.MoveToRecycleBin(check.CanonicalPath, out var err)
                : shell.DeletePermanently(check.CanonicalPath, isDir, out err);

            if (ok)
            {
                res.SucceededCount++;
                res.ReclaimedBytes += size;
            }
            else
            {
                res.FailedCount++;
                res.Errors.Add($"{check.CanonicalPath}: {err}");
            }
        }
        res.Succeeded = res.SucceededCount > 0 || res.FailedCount == 0;
        res.Message = $"Deleted {res.SucceededCount} item(s), {res.FailedCount} failed.";
    }

    private static void ExecuteDeleteRegistry(ElevatedJobRequest req, ElevatedJobResult res, RegistrySafetyValidator validator, WindowsRegistryService registry)
    {
        foreach (var target in req.RegistryTargets)
        {
            var check = validator.ValidateForDeletion(target.Hive, target.View, target.SubKeyPath, target.ValueName);
            if (!check.IsAllowed)
            {
                res.FailedCount++;
                res.Errors.Add($"Blocked '{check.FullPath}': {check.Reason}");
                continue;
            }

            if (registry.DeleteKeyOrValue(target.Hive, target.View, target.SubKeyPath, target.ValueName, out var err))
                res.SucceededCount++;
            else
            {
                res.FailedCount++;
                res.Errors.Add($"{check.FullPath}: {err}");
            }
        }
        res.Succeeded = res.FailedCount == 0;
        res.Message = $"Removed {res.SucceededCount} registry item(s), {res.FailedCount} failed.";
    }

    private static void ExecuteImportRegistry(ElevatedJobRequest req, ElevatedJobResult res, WindowsRegistryService registry)
    {
        if (string.IsNullOrWhiteSpace(req.RegFileToImport) || !File.Exists(req.RegFileToImport))
        {
            res.Succeeded = false;
            res.Message = "Backup .reg file not found.";
            return;
        }
        var ok = registry.ImportRegFileAsync(req.RegFileToImport).GetAwaiter().GetResult();
        res.Succeeded = ok;
        res.SucceededCount = ok ? 1 : 0;
        res.Message = ok ? "Registry backup restored." : "reg.exe import returned non-zero exit code.";
    }

    private static void ExecuteToggleStartup(ElevatedJobRequest req, ElevatedJobResult res, WindowsRegistryService registry)
    {
        if (!Enum.TryParse<StartupLocationType>(req.StartupSubKey, out var loc) || string.IsNullOrWhiteSpace(req.StartupValueName))
        {
            res.Succeeded = false;
            res.Message = "Invalid startup toggle parameters.";
            return;
        }
        var ok = registry.SetStartupApproved(loc, req.StartupValueName, req.StartupEnable, out var err);
        res.Succeeded = ok;
        res.SucceededCount = ok ? 1 : 0;
        res.Message = ok ? "Startup item updated." : err;
    }

    private static void ExecuteRestorePoint(ElevatedJobRequest req, ElevatedJobResult res)
    {
        var desc = string.IsNullOrWhiteSpace(req.RestorePointDescription)
            ? "NEXUS CLEAN Safety Restore Point"
            : req.RestorePointDescription;

        var info = new NativeMethods.RESTOREPOINTINFOW
        {
            dwEventType = NativeMethods.BEGIN_SYSTEM_CHANGE,
            dwRestorePtType = NativeMethods.APPLICATION_UNINSTALL,
            llSequenceNumber = 0,
            szDescription = desc.Length > 250 ? desc[..250] : desc
        };

        if (!NativeMethods.SRSetRestorePointW(ref info, out var status) || status.nStatus != 0)
        {
            res.Succeeded = false;
            res.Message = $"System Restore Point failed (status {status.nStatus}). Ensure System Protection is enabled on C:.";
            return;
        }

        info.dwEventType = NativeMethods.END_SYSTEM_CHANGE;
        info.llSequenceNumber = status.llSequenceNumber;
        NativeMethods.SRSetRestorePointW(ref info, out _);
        res.Succeeded = true;
        res.SucceededCount = 1;
        res.Message = $"System Restore Point created: {desc}";
    }

    private static void WriteResult(string path, ElevatedJobResult result)
    {
        try
        {
            var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch { }
    }
}
