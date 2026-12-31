using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;

namespace NexusClean.Windows.Security;

public sealed class RegistrySafetyValidator : IRegistrySafetyValidator
{
    private static readonly string[] BlockedPrefixes =
    [
        @"SYSTEM",
        @"SAM",
        @"SECURITY",
        @"HARDWARE",
        @"BCD",
        @"SOFTWARE\Microsoft\Windows",
        @"SOFTWARE\Microsoft\Windows NT",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows NT",
        @"SOFTWARE\Microsoft\Windows Defender",
        @"SOFTWARE\Policies",
        @"SOFTWARE\WOW6432Node\Policies",
        @"SOFTWARE\Microsoft\Cryptography",
        @"SOFTWARE\Classes",
        @"SOFTWARE\WOW6432Node\Classes",
        @"SOFTWARE\Microsoft\SystemCertificates",
        @"SOFTWARE\Microsoft\Active Setup",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing"
    ];

    private static readonly string[] AllowedRoots =
    [
        @"SOFTWARE\",
        @"Software\"
    ];

    public RegistryValidationResult ValidateForDeletion(
        RegistryHiveKind hive,
        RegistryViewKind view,
        string subKeyPath,
        string? valueName = null)
    {
        var hiveName = hive == RegistryHiveKind.Hklm ? "HKLM" : "HKCU";
        if (string.IsNullOrWhiteSpace(subKeyPath))
            return RegistryValidationResult.Block(hiveName, "Cannot delete a root registry hive.");

        var normalized = subKeyPath.Trim().Trim('\\').Replace('/', '\\');
        var full = string.IsNullOrEmpty(valueName)
            ? $"{hiveName}\\{normalized}"
            : $"{hiveName}\\{normalized}\\{valueName}";

        if (normalized.Contains('\0') || normalized.Contains(".."))
            return RegistryValidationResult.Block(full, "Malformed registry path.");

        // Must be under SOFTWARE\... and at least 2 levels deep (e.g. SOFTWARE\Vendor\App or SOFTWARE\...\Uninstall\App)
        if (!AllowedRoots.Any(r => normalized.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
            return RegistryValidationResult.Block(full, "Only application keys under SOFTWARE are permitted.");

        var segments = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            return RegistryValidationResult.Block(full, "Cannot delete top-level SOFTWARE key.");

        // Allow specific Uninstall subkey (e.g. SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\<App>) ONLY when >= 6 segments
        var isUninstallSubkey =
            (normalized.StartsWith(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\", StringComparison.OrdinalIgnoreCase) ||
             normalized.StartsWith(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\", StringComparison.OrdinalIgnoreCase))
            && segments.Length >= 5 && !string.IsNullOrWhiteSpace(segments[^1]);

        if (!isUninstallSubkey)
        {
            foreach (var prefix in BlockedPrefixes)
            {
                if (normalized.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                    normalized.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return RegistryValidationResult.Block(full, $"Protected Windows registry area ({prefix}).");
                }
            }

            // Prevent deleting generic vendor root like SOFTWARE\Microsoft or SOFTWARE\Google
            if (segments.Length == 2 &&
                (segments[1].Equals("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                 segments[1].Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase) ||
                 segments[1].Equals("Classes", StringComparison.OrdinalIgnoreCase) ||
                 segments[1].Equals("Policies", StringComparison.OrdinalIgnoreCase)))
            {
                return RegistryValidationResult.Block(full, "Protected top-level vendor registry key.");
            }
        }

        // Test isolation convenience: always explicitly allow HKCU\Software\NexusClean_Test_*
        if (hive == RegistryHiveKind.Hkcu &&
            normalized.StartsWith(@"Software\NexusClean_Test_", StringComparison.OrdinalIgnoreCase))
        {
            return RegistryValidationResult.Allow(full);
        }

        return RegistryValidationResult.Allow(full);
    }

    public RegistryValidationResult ValidateForBackupExport(RegistryHiveKind hive, string subKeyPath)
    {
        var hiveName = hive == RegistryHiveKind.Hklm ? "HKLM" : "HKCU";
        if (string.IsNullOrWhiteSpace(subKeyPath))
            return RegistryValidationResult.Block(hiveName, "Registry path cannot be empty for backup.");

        var normalized = subKeyPath.Trim().Trim('\\');
        return RegistryValidationResult.Allow($"{hiveName}\\{normalized}");
    }
}
