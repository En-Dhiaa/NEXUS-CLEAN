using System.Diagnostics;
using Microsoft.Win32;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;

namespace NexusClean.Windows.Services;

public sealed class WindowsRegistryService : IWindowsRegistryService
{
    private readonly IRegistrySafetyValidator _validator;

    public WindowsRegistryService(IRegistrySafetyValidator validator)
    {
        _validator = validator;
    }

    public static RegistryKey OpenBaseKey(RegistryHiveKind hive, RegistryViewKind view)
    {
        var rHive = hive == RegistryHiveKind.Hklm ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        var rView = view == RegistryViewKind.View32 ? RegistryView.Registry32 : RegistryView.Registry64;
        return RegistryKey.OpenBaseKey(rHive, rView);
    }

    public bool KeyExists(RegistryHiveKind hive, RegistryViewKind view, string subKeyPath)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey(subKeyPath, writable: false);
            return sub != null;
        }
        catch
        {
            return false;
        }
    }

    public List<string> EnumerateSubKeys(RegistryHiveKind hive, RegistryViewKind view, string parentSubKey)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey(parentSubKey, writable: false);
            return sub?.GetSubKeyNames().ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public List<string> EnumerateValueNames(RegistryHiveKind hive, RegistryViewKind view, string subKey)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey(subKey, writable: false);
            return sub?.GetValueNames().ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    public object? GetValue(RegistryHiveKind hive, RegistryViewKind view, string subKey, string valueName)
    {
        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey(subKey, writable: false);
            return sub?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> ExportKeyAsync(
        RegistryHiveKind hive,
        RegistryViewKind view,
        string subKeyPath,
        string outputRegFile,
        CancellationToken ct = default)
    {
        var check = _validator.ValidateForBackupExport(hive, subKeyPath);
        if (!check.IsAllowed) return false;

        var hivePrefix = hive == RegistryHiveKind.Hklm ? "HKLM" : "HKCU";
        var fullKey = $"{hivePrefix}\\{subKeyPath.Trim('\\')}";
        var regSwitch = view == RegistryViewKind.View32 ? "/reg:32" : "/reg:64";

        Directory.CreateDirectory(Path.GetDirectoryName(outputRegFile)!);
        var psi = new ProcessStartInfo("reg.exe", $"export \"{fullKey}\" \"{outputRegFile}\" /y {regSwitch}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi);
        if (proc == null) return false;
        await proc.WaitForExitAsync(ct);
        return proc.ExitCode == 0 && File.Exists(outputRegFile) && new FileInfo(outputRegFile).Length > 0;
    }

    public async Task<bool> ImportRegFileAsync(string regFilePath, CancellationToken ct = default)
    {
        if (!File.Exists(regFilePath)) return false;

        var psi = new ProcessStartInfo("reg.exe", $"import \"{regFilePath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi);
        if (proc == null) return false;
        await proc.WaitForExitAsync(ct);
        return proc.ExitCode == 0;
    }

    public bool DeleteKeyOrValue(
        RegistryHiveKind hive,
        RegistryViewKind view,
        string subKeyPath,
        string valueName,
        out string error)
    {
        error = string.Empty;
        var check = _validator.ValidateForDeletion(hive, view, subKeyPath, valueName);
        if (!check.IsAllowed)
        {
            error = check.Reason;
            return false;
        }

        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            if (string.IsNullOrEmpty(valueName))
            {
                baseKey.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
            }
            else
            {
                using var sub = baseKey.OpenSubKey(subKeyPath, writable: true);
                sub?.DeleteValue(valueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool? GetStartupApproved(StartupLocationType location, string valueName)
    {
        var (hive, approvedPath, view) = GetApprovedLocation(location);
        if (approvedPath == null) return null;

        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey(approvedPath, writable: false);
            if (sub?.GetValue(valueName) is byte[] bytes && bytes.Length >= 1)
            {
                // Windows StartupApproved: 0x02 / 0x06 = enabled, odd (0x03 / 0x01) = disabled
                return (bytes[0] & 0x01) == 0;
            }
        }
        catch { }
        return null;
    }

    public bool SetStartupApproved(StartupLocationType location, string valueName, bool enabled, out string error)
    {
        error = string.Empty;
        var (hive, approvedPath, view) = GetApprovedLocation(location);
        if (approvedPath == null)
        {
            error = "Unsupported startup approval location.";
            return false;
        }

        try
        {
            using var baseKey = OpenBaseKey(hive, view);
            using var sub = baseKey.CreateSubKey(approvedPath, writable: true);
            if (sub == null)
            {
                error = "Unable to open StartupApproved registry key.";
                return false;
            }

            var data = new byte[12];
            data[0] = enabled ? (byte)0x02 : (byte)0x03;
            if (!enabled)
            {
                BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            }
            sub.SetValue(valueName, data, RegistryValueKind.Binary);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static (RegistryHiveKind Hive, string? Path, RegistryViewKind View) GetApprovedLocation(StartupLocationType location) => location switch
    {
        StartupLocationType.HkcuRun => (RegistryHiveKind.Hkcu, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", RegistryViewKind.View64),
        StartupLocationType.HkcuRun32 => (RegistryHiveKind.Hkcu, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", RegistryViewKind.View64),
        StartupLocationType.HklmRun => (RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", RegistryViewKind.View64),
        StartupLocationType.HklmRun32 => (RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", RegistryViewKind.View64),
        StartupLocationType.UserStartupFolder => (RegistryHiveKind.Hkcu, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", RegistryViewKind.View64),
        StartupLocationType.CommonStartupFolder => (RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", RegistryViewKind.View64),
        _ => (RegistryHiveKind.Hkcu, null, RegistryViewKind.View64)
    };
}
