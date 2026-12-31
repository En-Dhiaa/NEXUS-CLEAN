using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;

namespace NexusClean.Windows.Security;

public sealed class SafetyPathValidator : ISafetyPathValidator
{
    private static readonly string[] ProtectedSystemDirSuffixes =
    [
        @"\Windows\System32",
        @"\Windows\SysWOW64",
        @"\Windows\WinSxS",
        @"\Windows\Boot",
        @"\Windows\Servicing",
        @"\Windows\SystemApps",
        @"\Windows\INF",
        @"\Windows\Fonts",
        @"\Windows\Globalization",
        @"\Windows\Assembly",
        @"\Windows\Microsoft.NET",
        @"\Boot",
        @"\Recovery",
        @"\System Volume Information",
        @"\$Recycle.Bin",
        @"\Config.Msi"
    ];

    private static readonly string[] SensitiveBrowserFileNames =
    [
        "login data",
        "login data for account",
        "bookmarks",
        "bookmarks.bak",
        "web data",
        "logins.json",
        "key4.db",
        "key3.db",
        "cert9.db",
        "places.sqlite",
        "cookies.sqlite",
        "cookies",
        "preferences",
        "secure preferences",
        "local state",
        "extension state"
    ];

    private readonly string _windowsDir;
    private readonly string _programFiles;
    private readonly string _programFilesX86;
    private readonly string _appBaseDir;
    private readonly HashSet<string> _protectedPersonalDirs;

    public SafetyPathValidator()
    {
        _windowsDir = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        _programFiles = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        _programFilesX86 = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        _appBaseDir = SafeFull(AppContext.BaseDirectory);

        _protectedPersonalDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddIfNotEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        AddIfNotEmpty(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        AddIfNotEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        AddIfNotEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        AddIfNotEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        AddIfNotEmpty(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    private void AddIfNotEmpty(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            _protectedPersonalDirs.Add(SafeFull(path));
    }

    public string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var trimmed = path.Trim().Trim('"');
        if (trimmed.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[4..];
        }
        return Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public PathValidationResult ValidateJunkDeletion(string path, IEnumerable<string>? userExclusions = null)
    {
        var baseCheck = ValidateCommon(path, userExclusions, allowPersonalSubfiles: false);
        if (!baseCheck.IsAllowed) return baseCheck;

        var fileName = Path.GetFileName(baseCheck.CanonicalPath).ToLowerInvariant();
        if (SensitiveBrowserFileNames.Contains(fileName))
            return PathValidationResult.Block(baseCheck.CanonicalPath, $"Protected browser credential/profile file: {fileName}");

        if (fileName.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".opdownload", StringComparison.OrdinalIgnoreCase))
        {
            return PathValidationResult.Block(baseCheck.CanonicalPath, "Active download file is protected.");
        }

        // Never allow deleting AppData / ProgramData root directly
        var localAppData = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var roamingAppData = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        var programData = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

        if (EqualsPath(baseCheck.CanonicalPath, localAppData) ||
            EqualsPath(baseCheck.CanonicalPath, roamingAppData) ||
            EqualsPath(baseCheck.CanonicalPath, programData))
        {
            return PathValidationResult.Block(baseCheck.CanonicalPath, "Application data root directory cannot be deleted.");
        }

        return baseCheck;
    }

    public PathValidationResult ValidateExplicitDeletion(string path, IEnumerable<string>? userExclusions = null)
    {
        // Allows user-chosen files inside Documents/Desktop/etc. via Drop Zone / Duplicate Finder,
        // while still blocking OS, Program Files, drive roots, app self, symlinks, and exact user roots.
        return ValidateCommon(path, userExclusions, allowPersonalSubfiles: true);
    }

    private PathValidationResult ValidateCommon(string path, IEnumerable<string>? userExclusions, bool allowPersonalSubfiles)
    {
        if (string.IsNullOrWhiteSpace(path))
            return PathValidationResult.Block(string.Empty, "Path is empty.");

        var raw = path.Trim().Trim('"');

        if (raw.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || raw.Contains('\0'))
            return PathValidationResult.Block(raw, "Path contains invalid characters.");

        if (raw.StartsWith(@"\\.\", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("PhysicalDrive", StringComparison.OrdinalIgnoreCase))
            return PathValidationResult.Block(raw, "Raw device paths are blocked.");

        // Reject explicit traversal segments before canonicalizing if suspicious
        var normalizedSegments = raw.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (normalizedSegments.Any(s => s == ".."))
            return PathValidationResult.Block(raw, "Path traversal segments ('..') are not allowed.");

        string canonical;
        try
        {
            canonical = NormalizePath(raw);
        }
        catch (Exception ex)
        {
            return PathValidationResult.Block(raw, $"Malformed path: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(canonical))
            return PathValidationResult.Block(raw, "Canonical path is empty.");

        // Block drive roots like C: or C:\
        if (canonical.Length <= 3 && canonical.Length >= 2 && canonical[1] == ':')
            return PathValidationResult.Block(canonical, "Drive root directory cannot be deleted.");

        // Block running application itself
        if (!string.IsNullOrEmpty(_appBaseDir) && IsSameOrUnder(canonical, _appBaseDir))
            return PathValidationResult.Block(canonical, "Cannot delete the running NEXUS CLEAN application.");

        // Block Windows & Program Files critical trees
        if (IsProtectedDirectory(canonical, out var protReason))
            return PathValidationResult.Block(canonical, protReason);

        // Block personal root directories (and subfiles when doing automatic junk cleaning)
        foreach (var personalRoot in _protectedPersonalDirs)
        {
            if (EqualsPath(canonical, personalRoot))
                return PathValidationResult.Block(canonical, "Protected user profile root directory.");

            if (!allowPersonalSubfiles &&
                !EqualsPath(personalRoot, SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))) &&
                IsSameOrUnder(canonical, personalRoot))
            {
                return PathValidationResult.Block(canonical, "Personal user folders (Documents/Desktop/Media) are protected from automatic cleaning.");
            }
        }

        // Check user exclusions
        if (IsExcludedByUser(canonical, userExclusions))
            return PathValidationResult.Block(canonical, "Excluded by user configuration.");

        // Check reparse point / symlink on target
        if (IsReparsePoint(canonical))
            return PathValidationResult.Block(canonical, "Symbolic link or reparse point skipped for safety.", isReparsePoint: true);

        return PathValidationResult.Allow(canonical, RequiresElevation(canonical));
    }

    public bool IsProtectedDirectory(string path, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            reason = "Path is empty.";
            return true;
        }

        string canonical;
        try { canonical = NormalizePath(path); }
        catch
        {
            reason = "Malformed path.";
            return true;
        }

        if (canonical.Length <= 3 && canonical.Length >= 2 && canonical[1] == ':')
        {
            reason = "Drive root is protected.";
            return true;
        }

        // Exact Windows root
        if (!string.IsNullOrEmpty(_windowsDir) && EqualsPath(canonical, _windowsDir))
        {
            reason = "Windows directory is protected.";
            return true;
        }

        // Program Files (exact root or under Program Files for non-uninstall protection)
        if (!string.IsNullOrEmpty(_programFiles) && IsSameOrUnder(canonical, _programFiles))
        {
            reason = "Program Files directory is protected.";
            return true;
        }

        if (!string.IsNullOrEmpty(_programFilesX86) && IsSameOrUnder(canonical, _programFilesX86))
        {
            reason = "Program Files (x86) directory is protected.";
            return true;
        }

        // Critical OS subtrees on any drive
        var checkPath = canonical + "\\";
        foreach (var suffix in ProtectedSystemDirSuffixes)
        {
            var marker = suffix + "\\";
            if (checkPath.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"Protected Windows system location ({suffix.TrimStart('\\')}).";
                return true;
            }
        }

        return false;
    }

    public bool IsReparsePoint(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var attrs = File.GetAttributes(path);
            return (attrs & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    public bool RequiresElevation(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var canonical = NormalizePath(path);
            if (!string.IsNullOrEmpty(_windowsDir) && IsSameOrUnder(canonical, _windowsDir)) return true;
            if (!string.IsNullOrEmpty(_programFiles) && IsSameOrUnder(canonical, _programFiles)) return true;
            if (!string.IsNullOrEmpty(_programFilesX86) && IsSameOrUnder(canonical, _programFilesX86)) return true;
            var programData = SafeFull(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            if (!string.IsNullOrEmpty(programData) && IsSameOrUnder(canonical, programData)) return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    public bool IsExcludedByUser(string path, IEnumerable<string>? userExclusions)
    {
        if (userExclusions == null || string.IsNullOrWhiteSpace(path)) return false;
        string canonical;
        try { canonical = NormalizePath(path); }
        catch { return false; }

        foreach (var raw in userExclusions)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                var excl = NormalizePath(raw);
                if (IsSameOrUnder(canonical, excl)) return true;
            }
            catch { }
        }
        return false;
    }

    private static bool EqualsPath(string a, string b)
        => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrUnder(string candidate, string root)
    {
        var c = candidate.TrimEnd('\\');
        var r = root.TrimEnd('\\');
        if (string.Equals(c, r, StringComparison.OrdinalIgnoreCase)) return true;
        return c.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static string SafeFull(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch { return path.TrimEnd('\\', '/'); }
    }
}
