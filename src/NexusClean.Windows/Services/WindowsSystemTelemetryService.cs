using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Windows.Native;

namespace NexusClean.Windows.Services;

public sealed class WindowsSystemTelemetryService : ISystemTelemetryService
{
    public bool IsProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public async Task<SystemSnapshot> CaptureSnapshotAsync(CancellationToken ct = default)
    {
        var (caption, version, build) = GetWindowsVersionInfo();
        var (totalMem, usedMem) = GetMemoryInfo();
        var drives = GetDrives();
        var cpuTask = SampleCpuUsagePercentAsync(ct);
        var healthTask = QueryStorageHealthAsync(ct);
        await Task.WhenAll(cpuTask, healthTask);

        return new SystemSnapshot
        {
            CapturedAt = DateTimeOffset.UtcNow,
            WindowsCaption = caption,
            WindowsVersion = version,
            WindowsBuild = build,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            MachineName = Environment.MachineName,
            IsElevated = IsProcessElevated(),
            CpuUsagePercent = cpuTask.Result,
            TotalMemoryBytes = totalMem,
            UsedMemoryBytes = usedMem,
            Drives = drives,
            TotalDiskBytes = drives.Sum(d => d.TotalBytes),
            UsedDiskBytes = drives.Sum(d => d.UsedBytes),
            FreeDiskBytes = drives.Sum(d => d.FreeBytes),
            DriveHealth = healthTask.Result
        };
    }

    public async Task<double> SampleCpuUsagePercentAsync(CancellationToken ct = default)
    {
        try
        {
            if (!NativeMethods.GetSystemTimes(out var idle1, out var kernel1, out var user1))
                return 0;

            await Task.Delay(350, ct);

            if (!NativeMethods.GetSystemTimes(out var idle2, out var kernel2, out var user2))
                return 0;

            var idleDelta = idle2.ToUInt64() - idle1.ToUInt64();
            var kernelDelta = kernel2.ToUInt64() - kernel1.ToUInt64();
            var userDelta = user2.ToUInt64() - user1.ToUInt64();
            var total = kernelDelta + userDelta;
            if (total == 0) return 0;

            var busy = total > idleDelta ? total - idleDelta : 0;
            return Math.Round(Math.Clamp(busy * 100.0 / total, 0, 100), 1);
        }
        catch
        {
            return 0;
        }
    }

    public List<DriveTelemetry> GetDrives()
    {
        var result = new List<DriveTelemetry>();
        var systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                result.Add(new DriveTelemetry
                {
                    Name = drive.Name.TrimEnd('\\'),
                    VolumeLabel = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel,
                    FileSystem = drive.DriveFormat,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace,
                    IsSystemDrive = string.Equals(drive.Name, systemRoot, StringComparison.OrdinalIgnoreCase)
                });
            }
            catch { }
        }
        return result;
    }

    public Task<List<StorageHealthInfo>> QueryStorageHealthAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var list = new List<StorageHealthInfo>();
            try
            {
                var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
                if (locatorType != null)
                {
                    dynamic? locator = Activator.CreateInstance(locatorType);
                    if (locator != null)
                    {
                        try
                        {
                            dynamic service = locator.ConnectServer(".", @"root\Microsoft\Windows\Storage");
                            dynamic disks = service.ExecQuery("SELECT FriendlyName, MediaType, HealthStatus, OperationalStatus FROM MSFT_PhysicalDisk");
                            foreach (dynamic disk in disks)
                            {
                                string name = Convert.ToString(disk.FriendlyName) ?? "Physical Disk";
                                int mediaCode = 0;
                                try { mediaCode = Convert.ToInt32(disk.MediaType); } catch { }
                                int healthCode = 0;
                                try { healthCode = Convert.ToInt32(disk.HealthStatus); } catch { }

                                var media = mediaCode switch
                                {
                                    3 => "HDD",
                                    4 => "SSD",
                                    5 => "SCM",
                                    _ => "Storage Drive"
                                };
                                var health = healthCode switch
                                {
                                    0 => "Healthy",
                                    1 => "Warning",
                                    2 => "Unhealthy",
                                    _ => "Unknown"
                                };

                                list.Add(new StorageHealthInfo
                                {
                                    DeviceName = name,
                                    MediaType = media,
                                    HealthStatus = health,
                                    OperationalStatus = health == "Healthy" ? "OK" : health,
                                    Details = "Reported via Windows Storage Management API",
                                    IsAvailable = true
                                });
                            }
                        }
                        catch (Exception ex)
                        {
                            list.Add(new StorageHealthInfo
                            {
                                DeviceName = "System Storage",
                                MediaType = "Unknown",
                                HealthStatus = "Unavailable",
                                OperationalStatus = "Limited Access",
                                Details = $"Storage health requires permission or hardware support ({ex.Message}).",
                                IsAvailable = false
                            });
                        }
                        finally
                        {
                            try { Marshal.ReleaseComObject(locator); } catch { }
                        }
                    }
                }
            }
            catch
            {
                list.Add(new StorageHealthInfo
                {
                    DeviceName = "System Storage",
                    MediaType = "Unknown",
                    HealthStatus = "Unavailable",
                    Details = "WMI storage provider unavailable on this system.",
                    IsAvailable = false
                });
            }

            if (list.Count == 0)
            {
                list.Add(new StorageHealthInfo
                {
                    DeviceName = "System Storage",
                    MediaType = "Unknown",
                    HealthStatus = "Unavailable",
                    Details = "No physical disk health telemetry reported by Windows.",
                    IsAvailable = false
                });
            }

            return list;
        }, ct);
    }

    private static (long Total, long Used) GetMemoryInfo()
    {
        try
        {
            var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            if (NativeMethods.GlobalMemoryStatusEx(ref mem))
            {
                var total = (long)mem.ullTotalPhys;
                var avail = (long)mem.ullAvailPhys;
                return (total, Math.Max(0, total - avail));
            }
        }
        catch { }
        return (0, 0);
    }

    private static (string Caption, string Version, string Build) GetWindowsVersionInfo()
    {
        try
        {
            var osInfo = new NativeMethods.OSVERSIONINFOEXW
            {
                dwOSVersionInfoSize = (uint)Marshal.SizeOf<NativeMethods.OSVERSIONINFOEXW>()
            };
            NativeMethods.RtlGetVersion(ref osInfo);

            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var displayVersion = key?.GetValue("DisplayVersion")?.ToString()
                                 ?? key?.GetValue("ReleaseId")?.ToString()
                                 ?? $"{osInfo.dwMajorVersion}.{osInfo.dwMinorVersion}";
            var productName = key?.GetValue("ProductName")?.ToString() ?? "Windows";
            if (osInfo.dwBuildNumber >= 22000 && productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                productName = productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);

            var ubr = key?.GetValue("UBR")?.ToString() ?? "0";
            return (productName, displayVersion, $"{osInfo.dwBuildNumber}.{ubr}");
        }
        catch
        {
            return ("Windows", Environment.OSVersion.Version.ToString(), Environment.OSVersion.Version.Build.ToString());
        }
    }
}
