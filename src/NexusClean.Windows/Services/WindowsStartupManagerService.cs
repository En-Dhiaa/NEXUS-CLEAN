using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Windows.Native;

namespace NexusClean.Windows.Services;

public sealed class WindowsStartupManagerService : IStartupManagerService
{
    private readonly IWindowsRegistryService _registry;
    private readonly IElevationService _elevation;

    private static readonly string[] ProtectedKeywords =
    [
        "windows defender", "securityhealth", "msmpeng", "defender",
        "antivirus", "avast", "kaspersky", "bitdefender", "malwarebytes",
        "eset", "norton", "mcafee", "crowdstrike", "ctfmon",
        "narrator", "osk", "magnify", "realtek", "igfx", "nvdisplay"
    ];

    public WindowsStartupManagerService(IWindowsRegistryService registry, IElevationService elevation)
    {
        _registry = registry;
        _elevation = elevation;
    }

    public Task<List<StartupItem>> GetStartupItemsAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<StartupItem>();

            ReadRunKey(items, RegistryHiveKind.Hkcu, RegistryViewKind.View64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", StartupLocationType.HkcuRun, "HKCU\\...\\Run (64-bit)", false);
            ReadRunKey(items, RegistryHiveKind.Hkcu, RegistryViewKind.View32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", StartupLocationType.HkcuRun32, "HKCU\\...\\Run (32-bit)", false);
            ReadRunKey(items, RegistryHiveKind.Hklm, RegistryViewKind.View64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", StartupLocationType.HklmRun, "HKLM\\...\\Run (64-bit)", true);
            ReadRunKey(items, RegistryHiveKind.Hklm, RegistryViewKind.View32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", StartupLocationType.HklmRun32, "HKLM\\...\\Run (32-bit)", true);

            ReadStartupFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupLocationType.UserStartupFolder, "User Startup Folder", false);
            ReadStartupFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupLocationType.CommonStartupFolder, "All Users Startup Folder", true);

            return items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }, ct);
    }

    private void ReadRunKey(
        List<StartupItem> items,
        RegistryHiveKind hive,
        RegistryViewKind view,
        string subKey,
        StartupLocationType locType,
        string locDisplay,
        bool requiresElevation)
    {
        foreach (var valueName in _registry.EnumerateValueNames(hive, view, subKey))
        {
            var cmd = _registry.GetValue(hive, view, subKey, valueName)?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(cmd)) continue;

            var exePath = ExtractExecutablePath(cmd);
            var enabled = _registry.GetStartupApproved(locType, valueName) ?? true;
            var sig = VerifyDigitalSignature(exePath, out var issuer);
            var publisher = GetFilePublisher(exePath, issuer);
            var isProtected = CheckIsProtected(valueName, exePath, publisher, out var reason);

            items.Add(new StartupItem
            {
                Id = $"{locType}:{valueName}",
                Name = valueName,
                Publisher = publisher,
                Command = cmd,
                ExecutablePath = exePath,
                Location = locType,
                LocationDisplay = locDisplay,
                RegistrySubKey = subKey,
                RegistryValueName = valueName,
                IsEnabled = enabled,
                IsProtectedSystem = isProtected,
                ProtectionReason = reason,
                SignatureStatus = sig,
                SignatureIssuer = issuer,
                ImpactEstimate = "Not Measured",
                RequiresElevation = requiresElevation
            });
        }
    }

    private void ReadStartupFolder(
        List<StartupItem> items,
        string folder,
        StartupLocationType locType,
        string locDisplay,
        bool requiresElevation)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var enabled = _registry.GetStartupApproved(locType, name) ?? true;
                var sig = VerifyDigitalSignature(file, out var issuer);
                var publisher = GetFilePublisher(file, issuer);
                var isProtected = CheckIsProtected(name, file, publisher, out var reason);

                items.Add(new StartupItem
                {
                    Id = $"{locType}:{name}",
                    Name = Path.GetFileNameWithoutExtension(name),
                    Publisher = publisher,
                    Command = file,
                    ExecutablePath = file,
                    Location = locType,
                    LocationDisplay = locDisplay,
                    RegistryValueName = name,
                    IsEnabled = enabled,
                    IsProtectedSystem = isProtected,
                    ProtectionReason = reason,
                    SignatureStatus = sig,
                    SignatureIssuer = issuer,
                    ImpactEstimate = "Not Measured",
                    RequiresElevation = requiresElevation
                });
            }
        }
        catch { }
    }

    public async Task<(bool Succeeded, string Message)> SetStartupEnabledAsync(StartupItem item, bool enabled, CancellationToken ct = default)
    {
        if (item.IsProtectedSystem && !enabled)
            return (false, $"Cannot disable protected system/security item: {item.ProtectionReason}");

        if (item.RequiresElevation && !_elevation.IsCurrentProcessElevated)
        {
            var req = new ElevatedJobRequest
            {
                Action = ElevatedActionType.ToggleHklmStartup,
                StartupSubKey = item.Location.ToString(),
                StartupValueName = item.RegistryValueName,
                StartupEnable = enabled
            };
            var res = await _elevation.ExecuteElevatedJobAsync(req, ct);
            if (res.Succeeded) item.IsEnabled = enabled;
            return (res.Succeeded, res.Succeeded ? $"Updated '{item.Name}'." : res.Message);
        }

        if (_registry.SetStartupApproved(item.Location, item.RegistryValueName, enabled, out var err))
        {
            item.IsEnabled = enabled;
            return (true, $"'{item.Name}' {(enabled ? "enabled" : "disabled")}.");
        }
        return (false, err);
    }

    public SignatureStatus VerifyDigitalSignature(string filePath, out string issuer)
    {
        issuer = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return SignatureStatus.FileNotFound;

        try
        {
            var fileInfo = new NativeMethods.WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<NativeMethods.WINTRUST_FILE_INFO>(),
                pcwszFilePath = filePath
            };
            var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(fileInfo));
            try
            {
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
                var trustData = new NativeMethods.WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<NativeMethods.WINTRUST_DATA>(),
                    dwUIChoice = NativeMethods.WTD_UI_NONE,
                    fdwRevocationChecks = NativeMethods.WTD_REVOKE_NONE,
                    dwUnionChoice = NativeMethods.WTD_CHOICE_FILE,
                    pInfoStruct = fileInfoPtr,
                    dwStateAction = NativeMethods.WTD_STATEACTION_VERIFY,
                    dwProvFlags = NativeMethods.WTD_SAFER_FLAG
                };

                var status = NativeMethods.WinVerifyTrust(IntPtr.Zero, NativeMethods.WINTRUST_ACTION_GENERIC_VERIFY_V2, ref trustData);
                trustData.dwStateAction = NativeMethods.WTD_STATEACTION_CLOSE;
                NativeMethods.WinVerifyTrust(IntPtr.Zero, NativeMethods.WINTRUST_ACTION_GENERIC_VERIFY_V2, ref trustData);

                try
                {
                    using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
                    issuer = cert.GetNameInfo(X509NameType.SimpleName, false);
                }
                catch { }

                return status switch
                {
                    0 => SignatureStatus.Valid,
                    NativeMethods.TRUST_E_NOSIGNATURE => SignatureStatus.Unsigned,
                    NativeMethods.TRUST_E_EXPLICIT_DISTRUST or NativeMethods.TRUST_E_SUBJECT_NOT_TRUSTED => SignatureStatus.Invalid,
                    _ => SignatureStatus.Unsigned
                };
            }
            finally
            {
                Marshal.FreeHGlobal(fileInfoPtr);
            }
        }
        catch
        {
            return SignatureStatus.Unknown;
        }
    }

    private static string ExtractExecutablePath(string command)
    {
        var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        if (expanded.StartsWith('"'))
        {
            var end = expanded.IndexOf('"', 1);
            if (end > 1) return expanded[1..end];
        }
        var exeIdx = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0) return expanded[..(exeIdx + 4)];
        return expanded.Split(' ')[0];
    }

    private static string GetFilePublisher(string exePath, string certIssuer)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(info.CompanyName)) return info.CompanyName.Trim();
            }
        }
        catch { }
        return !string.IsNullOrWhiteSpace(certIssuer) ? certIssuer : "Unknown Publisher";
    }

    private static bool CheckIsProtected(string name, string exePath, string publisher, out string reason)
    {
        var combined = $"{name} {exePath} {publisher}".ToLowerInvariant();
        foreach (var kw in ProtectedKeywords)
        {
            if (combined.Contains(kw))
            {
                reason = $"Windows security, hardware, or accessibility component ({kw}).";
                return true;
            }
        }
        reason = string.Empty;
        return false;
    }
}
