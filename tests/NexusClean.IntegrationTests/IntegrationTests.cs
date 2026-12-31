using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using NexusClean.Application.Services;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;
using NexusClean.Infrastructure.Backup;
using NexusClean.Infrastructure.Persistence;
using NexusClean.Infrastructure.Reporting;
using NexusClean.Windows.Security;
using NexusClean.Windows.Services;
using Xunit;

namespace NexusClean.IntegrationTests;

public sealed class IsolatedWorkspaceFixture : IDisposable
{
    public string RootDir { get; }
    public SqliteHistoryRepository History { get; }
    public JsonSettingsStore Settings { get; }
    public SafetyPathValidator PathValidator { get; } = new();
    public RegistrySafetyValidator RegValidator { get; } = new();
    public WindowsShellOperationsService Shell { get; } = new();
    public WindowsRegistryService Registry { get; }
    public BackupService Backup { get; }

    public IsolatedWorkspaceFixture()
    {
        RootDir = Path.Combine(Path.GetTempPath(), $"NexusClean_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootDir);
        History = new SqliteHistoryRepository(Path.Combine(RootDir, "test.db"));
        Settings = new JsonSettingsStore(Path.Combine(RootDir, "settings.json"));
        Registry = new WindowsRegistryService(RegValidator);
        var elev = new ElevationService(new WindowsSystemTelemetryService());
        Backup = new BackupService(History, Registry, elev, Path.Combine(RootDir, "Backups"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDir))
                Directory.Delete(RootDir, recursive: true);
        }
        catch { }
    }
}

public class DuplicateFinderIntegrationTests
{
    [Fact]
    public async Task DetectsExactSha256Duplicates_SkipsUnique_PreservesOriginal_AndSmartSelectsSafely()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var scanDir = Path.Combine(fx.RootDir, "dup_scan");
        Directory.CreateDirectory(scanDir);

        var contentA = new byte[4096];
        new Random(42).NextBytes(contentA);
        var contentUnique = new byte[4096];
        new Random(99).NextBytes(contentUnique);

        var f1 = Path.Combine(scanDir, "alpha.bin");
        var f2 = Path.Combine(scanDir, "beta_copy.bin");
        var f3 = Path.Combine(scanDir, "unique.bin");
        await File.WriteAllBytesAsync(f1, contentA);
        await File.WriteAllBytesAsync(f2, contentA);
        await File.WriteAllBytesAsync(f3, contentUnique);

        var svc = new DuplicateFinderService(fx.PathValidator, fx.Shell, fx.History);
        var result = await svc.ScanAsync(new DuplicateScanOptions
        {
            TargetPaths = [scanDir],
            MinFileSizeBytes = 100
        });

        Assert.Single(result.Groups);
        Assert.Equal(2, result.Groups[0].Files.Count);
        Assert.Equal(4096, result.TotalWastedBytes);
        // Never auto-selects before explicit user action
        Assert.All(result.Groups[0].Files, f => Assert.False(f.IsSelected));

        // Smart Select preserves exactly 1 original
        svc.SmartSelect(result.Groups);
        Assert.Equal(1, result.Groups[0].Files.Count(f => f.IsSelected));
        Assert.Equal(1, result.Groups[0].Files.Count(f => !f.IsSelected && f.IsOriginal));

        // Permanent delete removes only the selected duplicate
        var delRes = await svc.DeleteSelectedAsync(result.Groups, DeletionMode.Permanent);
        Assert.Equal(1, delRes.DeletedCount);
        Assert.Equal(4096, delRes.ReclaimedBytes);
        Assert.True(File.Exists(f1) || File.Exists(f2));
        Assert.False(File.Exists(f1) && File.Exists(f2));
        Assert.True(File.Exists(f3));
    }
}

public class RegistryBackupAndRestoreTests
{
    [Fact]
    public async Task ExportDeleteVerifyIntegrityAndRestore_IsolatedHkcuKey()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var subKey = $@"Software\NexusClean_Test_{Guid.NewGuid():N}\AppState";

        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(subKey))
            {
                k!.SetValue("TestValue", "NEXUS-OK");
                k.SetValue("Counter", 42, RegistryValueKind.DWord);
            }

            // 1. Backup
            var bak = await fx.Backup.BackupRegistryKeyAsync("op-test", "Isolated test key", RegistryHiveKind.Hkcu, RegistryViewKind.View64, subKey);
            Assert.NotNull(bak);
            Assert.Equal(BackupIntegrityStatus.Verified, await fx.Backup.VerifyIntegrityAsync(bak!.Id));

            // 2. Delete
            Assert.True(fx.Registry.DeleteKeyOrValue(RegistryHiveKind.Hkcu, RegistryViewKind.View64, subKey, string.Empty, out var err), err);
            Assert.False(fx.Registry.KeyExists(RegistryHiveKind.Hkcu, RegistryViewKind.View64, subKey));

            // 3. Restore
            var restore = await fx.Backup.RestoreAsync(bak.Id);
            Assert.True(restore.Succeeded, restore.Message);
            Assert.True(fx.Registry.KeyExists(RegistryHiveKind.Hkcu, RegistryViewKind.View64, subKey));
            Assert.Equal("NEXUS-OK", fx.Registry.GetValue(RegistryHiveKind.Hkcu, RegistryViewKind.View64, subKey, "TestValue"));

            // 4. Tampering detection: corrupt backup file and verify integrity fails cleanly
            await File.AppendAllTextAsync(bak.BackupFilePath, "TAMPERED");
            Assert.Equal(BackupIntegrityStatus.Corrupted, await fx.Backup.VerifyIntegrityAsync(bak.Id));
            var badRestore = await fx.Backup.RestoreAsync(bak.Id);
            Assert.False(badRestore.Succeeded);
        }
        finally
        {
            var rootToClean = subKey.Split('\\')[0] + "\\" + subKey.Split('\\')[1];
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(rootToClean, throwOnMissingSubKey: false); } catch { }
        }
    }
}

public class SecurityAndDropZoneTests
{
    [Fact]
    public async Task DropZone_BlocksSystemPaths_AndSecureErasesIsolatedFile()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var file = Path.Combine(fx.RootDir, "secret.txt");
        await File.WriteAllTextAsync(file, "sensitive-test-payload-1234567890");

        var svc = new DropZoneService(fx.PathValidator, fx.Shell, fx.History);
        var items = await svc.InspectPathsAsync([file, @"C:\Windows\System32"]);

        var protectedItem = items.Single(i => i.Path.Contains("System32"));
        Assert.True(protectedItem.IsProtected);
        Assert.False(protectedItem.IsSelected);

        var safeItem = items.Single(i => i.Path == file);
        Assert.False(safeItem.IsProtected);

        var res = await svc.ExecuteDeletionAsync([safeItem, protectedItem], DeletionMode.SecureErase, secureErasePasses: 1);
        Assert.Equal(1, res.DeletedCount);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task JunctionSymlink_IsNeverTraversedByDeleteOrDuplicateScan()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var realTargetDir = Path.Combine(fx.RootDir, "real_target");
        Directory.CreateDirectory(realTargetDir);
        var targetFile = Path.Combine(realTargetDir, "precious.txt");
        await File.WriteAllTextAsync(targetFile, "do-not-delete");

        var junctionDir = Path.Combine(fx.RootDir, "junction_link");
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{realTargetDir}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        });
        p!.WaitForExit(5000);
        if (!Directory.Exists(junctionDir)) return;

        try
        {
            Assert.True(fx.PathValidator.IsReparsePoint(junctionDir));
            Assert.False(fx.PathValidator.ValidateExplicitDeletion(junctionDir).IsAllowed);

            var dupSvc = new DuplicateFinderService(fx.PathValidator, fx.Shell, fx.History);
            var scan = await dupSvc.ScanAsync(new DuplicateScanOptions { TargetPaths = [junctionDir], MinFileSizeBytes = 1, IgnoreReparsePoints = true });
            Assert.True(scan.ReparsePointsSkipped >= 1);
            Assert.True(File.Exists(targetFile));
        }
        finally
        {
            try { Directory.Delete(junctionDir, recursive: false); } catch { }
        }
    }

    [Fact]
    public async Task LockedFile_IsDetectedGracefully()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var locked = Path.Combine(fx.RootDir, "locked.tmp");
        await File.WriteAllTextAsync(locked, "in-use");
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(fx.Shell.IsFileInUse(locked));
        }
        Assert.False(fx.Shell.IsFileInUse(locked));
    }
}

public class SystemSettingsAndReportingTests
{
    [Fact]
    public async Task InstalledAppsDetection_ReturnsRealWindowsApps()
    {
        var svc = new WindowsInstalledAppsService();
        var apps = await svc.GetInstalledApplicationsAsync(includeSystemComponents: false);
        Assert.NotNull(apps);
        Assert.NotEmpty(apps);
    }

    [Fact]
    public async Task Settings_SqlHistory_CsvAndPdfExports_PersistAndRenderCleanly()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var cfg = new AppSettings { LanguageCode = "ar", MinFileAgeHours = 48, ExcludedDirectories = [@"D:\Keep"] };
        await fx.Settings.SaveAsync(cfg);
        var reloaded = await fx.Settings.LoadAsync();
        Assert.Equal("ar", reloaded.LanguageCode);
        Assert.Equal(48, reloaded.MinFileAgeHours);
        Assert.Contains(@"D:\Keep", reloaded.ExcludedDirectories);

        await fx.History.AddActivityAsync(new ActivityHistoryEntry
        {
            OperationType = OperationType.SmartClean,
            Title = "Integration Test Cleanup",
            ItemsAffected = 15,
            BytesReclaimed = 25_000_000,
            Summary = "Cleaned 15 items"
        });
        var acts = await fx.History.GetActivitiesAsync();
        Assert.Single(acts);

        var exporter = new ReportExportService();
        var csvPath = Path.Combine(fx.RootDir, "report.csv");
        var pdfPath = Path.Combine(fx.RootDir, "report.pdf");
        await exporter.ExportHistoryCsvAsync(csvPath, acts);
        await exporter.ExportHistoryPdfAsync(pdfPath, acts, "Test Report");

        Assert.True(File.Exists(csvPath) && new FileInfo(csvPath).Length > 50);
        Assert.True(File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 1000);
        var header = new byte[4];
        using (var fs = File.OpenRead(pdfPath)) _ = fs.Read(header, 0, 4);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(header));
    }

    [Fact]
    public async Task EmptyFoldersScanner_FindsAndRemovesOnlyEmptyDirs()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var root = Path.Combine(fx.RootDir, "empty_test");
        var emptyDir = Path.Combine(root, "sub_empty");
        var nonEmptyDir = Path.Combine(root, "sub_full");
        Directory.CreateDirectory(emptyDir);
        Directory.CreateDirectory(nonEmptyDir);
        await File.WriteAllTextAsync(Path.Combine(nonEmptyDir, "keep.txt"), "data");

        var svc = new EmptyFoldersService(fx.PathValidator, fx.Shell, fx.History);
        var found = await svc.ScanAsync([root]);
        Assert.Single(found);
        Assert.Equal(emptyDir, found[0].FullPath);

        var del = await svc.DeleteAsync(found);
        Assert.Equal(1, del.DeletedCount);
        Assert.False(Directory.Exists(emptyDir));
        Assert.True(Directory.Exists(nonEmptyDir));
    }

    [Fact]
    public void ShellOperations_MoveToRecycleBin_RemovesIsolatedTempFile()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var file = Path.Combine(fx.RootDir, "rb_isolated_sample.tmp");
        File.WriteAllText(file, "nexus-clean-recycle-bin-test");
        Assert.True(File.Exists(file));

        var ok = fx.Shell.MoveToRecycleBin(file, out var err);
        Assert.True(ok, err);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task DuplicateScan_RespectsCancellationToken()
    {
        using var fx = new IsolatedWorkspaceFixture();
        var dir = Path.Combine(fx.RootDir, "cancel_test");
        Directory.CreateDirectory(dir);
        for (int i = 0; i < 10; i++)
            await File.WriteAllBytesAsync(Path.Combine(dir, $"f_{i}.bin"), new byte[1024]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var svc = new DuplicateFinderService(fx.PathValidator, fx.Shell, fx.History);
        var result = await svc.ScanAsync(new DuplicateScanOptions { TargetPaths = [dir], MinFileSizeBytes = 1 }, ct: cts.Token);
        Assert.True(result.WasCancelled);
    }
}
