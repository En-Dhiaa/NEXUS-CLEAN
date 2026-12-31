using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;

namespace NexusClean.Windows.Services;

public sealed class WindowsInstalledAppsService : IInstalledAppsService
{
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public Task<List<InstalledApplication>> GetInstalledApplicationsAsync(bool includeSystemComponents = false, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var apps = new List<InstalledApplication>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var locations = new (RegistryHiveKind Hive, RegistryViewKind View, AppInstallSource Source)[]
            {
                (RegistryHiveKind.Hklm, RegistryViewKind.View64, AppInstallSource.Registry64),
                (RegistryHiveKind.Hklm, RegistryViewKind.View32, AppInstallSource.Registry32),
                (RegistryHiveKind.Hkcu, RegistryViewKind.View64, AppInstallSource.RegistryUser),
                (RegistryHiveKind.Hkcu, RegistryViewKind.View32, AppInstallSource.RegistryUser)
            };

            foreach (var (hive, view, source) in locations)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var baseKey = WindowsRegistryService.OpenBaseKey(hive, view);
                    using var uninstall = baseKey.OpenSubKey(UninstallSubKey, writable: false);
                    if (uninstall == null) continue;

                    foreach (var subName in uninstall.GetSubKeyNames())
                    {
                        using var appKey = uninstall.OpenSubKey(subName, writable: false);
                        if (appKey == null) continue;

                        var displayName = appKey.GetValue("DisplayName")?.ToString()?.Trim();
                        if (string.IsNullOrWhiteSpace(displayName)) continue;

                        var sysComp = ConvertToInt(appKey.GetValue("SystemComponent"));
                        if (sysComp == 1 && !includeSystemComponents) continue;

                        var releaseType = appKey.GetValue("ReleaseType")?.ToString();
                        if (!includeSystemComponents && !string.IsNullOrWhiteSpace(releaseType) &&
                            (releaseType.Equals("Security Update", StringComparison.OrdinalIgnoreCase) ||
                             releaseType.Equals("Update", StringComparison.OrdinalIgnoreCase) ||
                             releaseType.Equals("Hotfix", StringComparison.OrdinalIgnoreCase)))
                            continue;

                        var version = appKey.GetValue("DisplayVersion")?.ToString()?.Trim() ?? string.Empty;
                        var dedupeKey = $"{displayName}|{version}|{hive}";
                        if (!seen.Add(dedupeKey)) continue;

                        var publisher = appKey.GetValue("Publisher")?.ToString()?.Trim() ?? string.Empty;
                        var installDateRaw = appKey.GetValue("InstallDate")?.ToString()?.Trim() ?? string.Empty;
                        var installLoc = appKey.GetValue("InstallLocation")?.ToString()?.Trim().Trim('"') ?? string.Empty;
                        var uninstallStr = appKey.GetValue("UninstallString")?.ToString()?.Trim() ?? string.Empty;
                        var quietUninstall = appKey.GetValue("QuietUninstallString")?.ToString()?.Trim() ?? string.Empty;
                        var icon = appKey.GetValue("DisplayIcon")?.ToString()?.Trim() ?? string.Empty;
                        var estSizeKb = ConvertToLong(appKey.GetValue("EstimatedSize"));
                        var winInstaller = ConvertToInt(appKey.GetValue("WindowsInstaller"));

                        var productCode = (winInstaller == 1 || (subName.StartsWith('{') && subName.EndsWith('}'))) &&
                                          Guid.TryParse(subName, out _)
                            ? subName
                            : string.Empty;

                        var effectiveSource = !string.IsNullOrEmpty(productCode) ? AppInstallSource.Msi : source;

                        if (string.IsNullOrWhiteSpace(uninstallStr)) continue;

                        apps.Add(new InstalledApplication
                        {
                            Id = $"{hive}_{view}_{subName}",
                            Name = displayName,
                            Publisher = string.IsNullOrWhiteSpace(publisher) ? "Unknown Publisher" : publisher,
                            Version = version,
                            InstallDate = FormatInstallDate(installDateRaw),
                            InstallLocation = installLoc,
                            EstimatedSizeBytes = estSizeKb > 0 ? estSizeKb * 1024L : EstimateQuickSize(installLoc),
                            UninstallString = uninstallStr,
                            QuietUninstallString = quietUninstall,
                            InstallSource = effectiveSource,
                            RegistryHive = hive,
                            RegistryView = view,
                            RegistryKeyPath = $"{UninstallSubKey}\\{subName}",
                            ProductCode = productCode,
                            DisplayIcon = icon,
                            IsSystemComponent = sysComp == 1
                        });
                    }
                }
                catch { }
            }

            // Read-only MSIX / Packaged Store Apps detection
            TryAppendMsixApps(apps, seen, ct);

            return apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }, ct);
    }

    private static void TryAppendMsixApps(List<InstalledApplication> apps, HashSet<string> seen, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -Command \"Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | Select-Object Name,Publisher,Version,InstallLocation,PackageFullName | ConvertTo-Json -Compress\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return;

            var json = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(4500))
            {
                try { proc.Kill(true); } catch { }
                return;
            }
            if (string.IsNullOrWhiteSpace(json) || ct.IsCancellationRequested) return;

            using var doc = JsonDocument.Parse(json);
            var elements = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : doc.RootElement.ValueKind == JsonValueKind.Object ? [doc.RootElement] : [];

            foreach (var el in elements)
            {
                var name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                var fullName = el.TryGetProperty("PackageFullName", out var fn) ? fn.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(fullName)) continue;
                var version = el.TryGetProperty("Version", out var v) ? v.GetString() ?? "" : "";
                var dedupeKey = $"MSIX|{fullName}";
                if (!seen.Add(dedupeKey)) continue;

                var pub = el.TryGetProperty("Publisher", out var p) ? CleanPublisher(p.GetString() ?? "") : "Microsoft Store";
                var loc = el.TryGetProperty("InstallLocation", out var l) ? l.GetString() ?? "" : "";

                apps.Add(new InstalledApplication
                {
                    Id = $"MSIX_{fullName}",
                    Name = name,
                    Publisher = pub,
                    Version = version,
                    InstallLocation = loc,
                    InstallSource = AppInstallSource.MsixStore,
                    PackageFullName = fullName,
                    UninstallString = $"powershell.exe -NoProfile -Command \"Remove-AppxPackage -Package '{fullName}'\""
                });
            }
        }
        catch { }
    }

    private static string CleanPublisher(string dn)
    {
        var part = dn.Split(',').FirstOrDefault(s => s.TrimStart().StartsWith("CN=", StringComparison.OrdinalIgnoreCase));
        return part != null ? part.Trim()[3..].Trim('"') : dn;
    }

    private static string FormatInstallDate(string raw)
    {
        if (raw.Length == 8 &&
            int.TryParse(raw[..4], out var y) &&
            int.TryParse(raw.Substring(4, 2), out var m) &&
            int.TryParse(raw.Substring(6, 2), out var d) &&
            m is >= 1 and <= 12 && d is >= 1 and <= 31)
        {
            return $"{y:0000}-{m:00}-{d:00}";
        }
        return raw;
    }

    private static long EstimateQuickSize(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return 0;
        try
        {
            long sum = 0;
            int count = 0;
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly))
            {
                try { sum += new FileInfo(f).Length; } catch { }
                if (++count > 200) break;
            }
            return sum;
        }
        catch
        {
            return 0;
        }
    }

    private static int ConvertToInt(object? value)
    {
        if (value == null) return 0;
        try { return Convert.ToInt32(value); } catch { return 0; }
    }

    private static long ConvertToLong(object? value)
    {
        if (value == null) return 0;
        try { return Convert.ToInt64(value); } catch { return 0; }
    }
}
