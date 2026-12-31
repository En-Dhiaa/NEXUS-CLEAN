using System.Xml.Linq;
using NexusClean.Application.Services;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;
using NexusClean.Infrastructure.Updates;
using NexusClean.Windows.Security;
using Xunit;

namespace NexusClean.UnitTests;

public class PathSafetyValidatorTests
{
    private readonly SafetyPathValidator _validator = new();

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"C:\Windows\SysWOW64\kernel32.dll")]
    [InlineData(@"C:\Windows\WinSxS\abc")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files (x86)\Test")]
    [InlineData(@"C:\Recovery\something")]
    [InlineData(@"C:\System Volume Information\x")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"C:\Users\Test\..\Windows\System32\x")]
    [InlineData("")]
    public void ProtectedAndMalformedPaths_MustBeBlocked(string path)
    {
        Assert.False(_validator.ValidateJunkDeletion(path).IsAllowed);
        Assert.False(_validator.ValidateExplicitDeletion(path).IsAllowed);
    }

    [Fact]
    public void RunningApplicationDirectory_MustBeBlocked()
    {
        var selfExe = Path.Combine(AppContext.BaseDirectory, "NexusClean.UnitTests.dll");
        Assert.False(_validator.ValidateExplicitDeletion(selfExe).IsAllowed);
        Assert.False(_validator.ValidateJunkDeletion(selfExe).IsAllowed);
    }

    [Theory]
    [InlineData(@"C:\Users\Test\AppData\Local\Google\Chrome\User Data\Default\Login Data")]
    [InlineData(@"C:\Users\Test\AppData\Local\Google\Chrome\User Data\Default\Bookmarks")]
    [InlineData(@"C:\Users\Test\AppData\Local\Google\Chrome\User Data\Default\Cookies")]
    [InlineData(@"C:\Users\Test\Downloads\movie.mp4.crdownload")]
    [InlineData(@"C:\Users\Test\Downloads\archive.part")]
    public void SensitiveBrowserAndActiveDownloads_MustBeBlockedFromJunkClean(string path)
    {
        Assert.False(_validator.ValidateJunkDeletion(path).IsAllowed);
    }

    [Fact]
    public void UserExcludedDirectory_MustBeBlocked()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "NexusClean_UnitExcl");
        var file = Path.Combine(tempDir, "keep.tmp");
        Assert.False(_validator.ValidateJunkDeletion(file, [tempDir]).IsAllowed);
    }
}

public class RegistrySafetyValidatorTests
{
    private readonly RegistrySafetyValidator _validator = new();

    [Theory]
    [InlineData(RegistryHiveKind.Hklm, @"SYSTEM\CurrentControlSet\Services\Tcpip")]
    [InlineData(RegistryHiveKind.Hklm, @"SAM\SAM")]
    [InlineData(RegistryHiveKind.Hklm, @"SECURITY\Policy")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows Defender")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\Policies\Microsoft")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\Classes\.txt")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run")]
    [InlineData(RegistryHiveKind.Hkcu, @"")]
    [InlineData(RegistryHiveKind.Hkcu, @"SOFTWARE")]
    public void CriticalSystemRegistryKeys_MustBeBlocked(RegistryHiveKind hive, string subKey)
    {
        Assert.False(_validator.ValidateForDeletion(hive, RegistryViewKind.View64, subKey).IsAllowed);
    }

    [Theory]
    [InlineData(RegistryHiveKind.Hkcu, @"Software\NexusClean_Test_Isolated\SampleApp")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\VendorName\SampleApp")]
    [InlineData(RegistryHiveKind.Hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MyTestApp")]
    public void ValidApplicationKeys_MustBeAllowed(RegistryHiveKind hive, string subKey)
    {
        Assert.True(_validator.ValidateForDeletion(hive, RegistryViewKind.View64, subKey).IsAllowed);
    }
}

public class HealthScoreCalculatorTests
{
    [Fact]
    public void HealthySystem_ProducesHighTransparentScore()
    {
        var snap = new SystemSnapshot
        {
            Drives = [new DriveTelemetry { Name = "C:", TotalBytes = 500_000_000_000, FreeBytes = 250_000_000_000, IsSystemDrive = true }],
            DetectedJunkBytes = 10_000_000,
            StartupAppsCount = 3,
            TotalMemoryBytes = 16_000_000_000,
            UsedMemoryBytes = 6_000_000_000,
            LastScanAt = DateTimeOffset.UtcNow,
            LastCleanAt = DateTimeOffset.UtcNow.AddDays(-1)
        };
        var score = HealthScoreCalculator.Calculate(snap);
        Assert.Equal(100, score.TotalScore);
        Assert.Equal("Excellent", score.GradeKey);
        Assert.Equal(5, score.Factors.Count);
        Assert.Equal(100, score.Factors.Sum(f => f.MaxScore));
    }

    [Fact]
    public void ConstrainedSystem_ProducesLowerScore()
    {
        var snap = new SystemSnapshot
        {
            Drives = [new DriveTelemetry { Name = "C:", TotalBytes = 500_000_000_000, FreeBytes = 15_000_000_000, IsSystemDrive = true }],
            DetectedJunkBytes = 6_000_000_000,
            StartupAppsCount = 28,
            TotalMemoryBytes = 16_000_000_000,
            UsedMemoryBytes = 15_000_000_000
        };
        var score = HealthScoreCalculator.Calculate(snap);
        Assert.True(score.TotalScore < 35);
    }
}

public class UtilitiesAndLocalizationTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1048576, "1 MB")]
    public void ByteFormatter_FormatsAccurately(long bytes, string expected)
        => Assert.Equal(expected, ByteFormatter.Format(bytes));

    [Theory]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("1.1.0", "1.0.9", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("0.9.9", "1.0.0", false)]
    public void SemVerComparison_Works(string candidate, string current, bool expected)
        => Assert.Equal(expected, GitHubUpdateService.IsNewerVersion(candidate, current));

    [Fact]
    public void LocalizationDictionaries_HaveExactKeyParity()
    {
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\src\NexusClean.App\Resources"));
        var enDoc = XDocument.Load(Path.Combine(dir, "Strings.en.xaml"));
        var arDoc = XDocument.Load(Path.Combine(dir, "Strings.ar.xaml"));

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var enKeys = enDoc.Descendants().Select(e => e.Attribute(x + "Key")?.Value).Where(k => k != null).ToHashSet();
        var arKeys = arDoc.Descendants().Select(e => e.Attribute(x + "Key")?.Value).Where(k => k != null).ToHashSet();

        Assert.Equal(enKeys, arKeys);
        Assert.True(enKeys.Count >= 90);
        Assert.All(arDoc.Descendants().Where(e => e.Attribute(x + "Key") != null), el => Assert.False(string.IsNullOrWhiteSpace(el.Value)));
    }
}
