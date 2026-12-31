# Security Policy

## Safety Architecture

NEXUS CLEAN is designed around strict least-privilege and defense-in-depth principles:

1. **Non-Elevated Main Process**: `NexusClean.App.exe` runs with `asInvoker`. Administrator privileges are requested **only on demand** for explicitly selected privileged actions via `NexusClean.Elevator.exe`.
2. **Independent Re-Validation**: `NexusClean.Elevator.exe` validates that the job manifest resides inside `%LocalAppData%\NexusClean\Temp\` and re-runs `SafetyPathValidator` and `RegistrySafetyValidator` on every target before executing any action.
3. **Hard-Blocked System Locations**: Drive roots, `Windows\System32`, `SysWOW64`, `WinSxS`, `Boot`, `Recovery`, `System Volume Information`, `Program Files` (for general deletion), the running application directory, raw device paths, `..` traversal, symbolic links, and NTFS junctions are hard-blocked.
4. **Browser & Credential Protection**: Saved passwords, login stores, bookmarks, browser profiles, and active downloads (`.crdownload`, `.part`, `.opdownload`) are never deleted by Smart Clean. Cookies and sessions require explicit separate opt-in confirmation.
5. **Mandatory Registry Backup & Integrity**: Selected registry keys are exported to `.reg` with SHA-256 hashes before removal and verified prior to restoration.
6. **Verified Updates Only**: Downloaded update packages from GitHub Releases must match the published `SHA256SUMS.txt` entry or they are deleted and blocked. Updates are never silently installed.
7. **No Security Tampering**: NEXUS CLEAN never disables or alters Windows Defender, Windows Firewall, UAC, or system security policies.

## Reporting a Vulnerability

Please report security issues privately through GitHub Security Advisories on `https://github.com/En-Dhiaa/NEXUS-CLEAN` rather than posting sensitive exploit details in public issues.
