# NEXUS CLEAN — Advanced Windows Care System

[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-36CFFF?style=flat-square)](https://github.com/En-Dhiaa/NEXUS-CLEAN/releases)
[![Framework](https://img.shields.io/badge/.NET-8%20LTS%20WPF-766BFF?style=flat-square)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/License-MIT-36D69A?style=flat-square)](LICENSE)

**NEXUS CLEAN** is a native Windows desktop system-care, cleaning, uninstallation, duplicate detection, and storage analysis suite built with **C# / .NET 8 / WPF**, Clean Architecture, SQLite, QuestPDF, and direct Windows API / Registry / Shell integrations.

Designed and engineered by **Eng. Dhiaa Abdulrahman Al-Hmiri** — *IT Engineer | Software Developer | Graphic Designer* (Sana'a, Republic of Yemen).

---

## Key Features (16 Production Modules)

1. **System Overview** — Live CPU %, RAM usage, fixed drive telemetry, Windows version/build (`RtlGetVersion`), storage health via Windows Storage Management API (where accessible), and a **transparent 100-point Health Score** with full itemized factor breakdown.
2. **Smart Clean** — Scans `%TEMP%`, `Windows\Temp`, crash dumps, WER reports, old diagnostic logs, thumbnail cache, optional Recycle Bin (unchecked by default), Windows Update & Delivery Optimization caches (UAC on-demand), Chrome/Edge/Firefox caches, Office, Adobe, dev tools, and desktop app caches. Never deletes passwords, bookmarks, cookies by default, user documents, active downloads, or files in use.
3. **Deep Clean** — DirectX/GPU shader caches, Store app temp caches, browser service workers, setup/Panther logs, stale prefetch (>30 days), and optional user-chosen folder patterns.
4. **Duplicate File Finder** — 4-stage detection pipeline: exact size → partial hash pre-filter → full streaming **SHA-256** → NTFS file identity (`GetFileInformationByHandle`) to skip hard links. Includes Smart Select, Select All Except Original, image preview, and hard safety protection against auto-selecting all copies in a group.
5. **Deep Uninstaller** — Enumerates 64-bit/32-bit HKLM/HKCU Uninstall keys, MSI codes, and MSIX/Store packages. Standard Uninstall backs up registry keys, optionally creates a Windows System Restore Point, runs the official uninstaller, then scans identity-verified leftover files/folders/shortcuts/registry keys. Forced Uninstall accepts `.exe`, `.lnk`, folder, or exact app name.
6. **DROP ZONE — DEEP DELETE** — Drag-and-drop deletion for files, folders, and shortcuts with **Safe Delete (Recycle Bin)**, **Permanent Delete**, and **Secure Erase (Overwrite)** with an honest SSD/NVMe wear-leveling disclaimer and strict protected-path blocking.
7. **Disk Analyzer** — Interactive squarified treemap with drill-down navigation, largest folders, largest files, extension distribution, and PDF/CSV export.
8. **Large Files Finder** — Configurable size threshold scanner with Explorer reveal and safe Recycle Bin removal (never auto-deletes).
9. **Startup Manager** — Reads HKCU/HKLM Run (64/32) & Startup folders, verifies live **Authenticode digital signatures** (`WinVerifyTrust`), protects Windows security/hardware/accessibility components, and toggles via `StartupApproved`.
10. **Privacy Cleaner** — Cleans Windows recent files, Jump Lists, and optional browser history/traces. Cookies & saved sessions are strictly isolated as unchecked opt-in items with explicit warnings. Passwords are never touched.
11. **Empty Folder Finder** — Safely detects and removes unused empty directories while skipping protected paths and reparse points.
12. **Restore Center** — Dedicated backup vault (`%LocalAppData%\NexusClean\Backups\`) storing SHA-256 verified `.reg` and file backups with integrity verification, one-click rollback, restore history, and manual System Restore Point creation.
13. **Scheduled Maintenance** — Recurring Daily/Weekly/Monthly safe cleanup tasks backed by SQLite and Windows Task Scheduler integration (`\NexusClean\`).
14. **Reports & Activity Logs** — SQLite-persisted history, structured JSON Lines diagnostics (`.jsonl`) + rolling daily `.log` files, and real **QuestPDF** + UTF-8 BOM **CSV** exports.
15. **Settings** — Dark / Light / System themes, custom accent color, live **English (LTR) ↔ العربية (RTL)** switching, excluded folders, minimum file age, backup retention, SQLite maintenance, and GitHub Releases update checker with **mandatory SHA-256 verification**.
16. **About Developer** — Developer card, version/build info, GitHub/portfolio links, update checker, and open-source licenses.

---

## Security & Architecture Highlights

- **Least-Privilege UAC**: Runs as `asInvoker` (standard user). Elevation is requested **only on demand** via the isolated helper binary `NexusClean.Elevator.exe` (`requireAdministrator`), which re-validates every target path and registry key independently before execution.
- **No Indiscriminate Registry Cleaning**: Only demonstrable vendor/application keys under `SOFTWARE\` or exact `Uninstall\` records are eligible — critical Windows/SYSTEM/SAM/SECURITY/Defender/Classes/SharedDLLs trees are hard-blocked.
- **Reparse Point Protection**: Symbolic links and NTFS junctions are never traversed or deleted through.
- **Self-Contained Deployment**: Includes the .NET 8 x64 runtime — no separate runtime installation required.

### Technology Stack Note
To ensure clean, self-contained compilation in offline or restricted build environments, `NEXUS CLEAN v1.0.0` pairs the official Microsoft & open-source packages (`Microsoft.Extensions.Hosting`, `Microsoft.Extensions.Logging`, `Microsoft.Data.Sqlite.Core`, `SQLitePCLRaw.bundle_e_sqlite3`, `QuestPDF`, `xUnit`) with three lightweight first-party modules:
- **NexusUI Design System** (pure WPF Fluent + Glassmorphism Dark/Light/RTL templates)
- **NexusClean.App.Mvvm** (`ObservableObject`, `RelayCommand`, `AsyncRelayCommand`)
- **NexusStructuredFileLoggerProvider** (rolling daily `.log` + structured `.jsonl` sink on `Microsoft.Extensions.Logging`)

---

## Download & Installation

Download the latest release from [GitHub Releases](https://github.com/En-Dhiaa/NEXUS-CLEAN/releases):

- **Installer**: `NEXUS-CLEAN-Setup-x64.exe` (supports non-administrator per-user install and optional all-users admin install, custom directory selection, Start Menu & optional Desktop shortcut, clean uninstall preserving user settings/backups)
- **Portable**: `NEXUS-CLEAN-Portable-x64.zip` (extract anywhere and run `NexusClean.App.exe`)
- **Verification**: Compare against `SHA256SUMS.txt` using PowerShell:
  ```powershell
  Get-FileHash .\NEXUS-CLEAN-Setup-x64.exe -Algorithm SHA256
  ```

> **Windows SmartScreen Notice (Unsigned Release):** Community builds published without an Authenticode EV/OV certificate may display a *"Windows protected your PC"* SmartScreen prompt. Verify the SHA-256 hash against `SHA256SUMS.txt` from the official GitHub Release before proceeding. See [`docs/CODE-SIGNING.md`](docs/CODE-SIGNING.md) for signing instructions.

---

## Building from Source

Requirements: Windows 10/11 x64, .NET 8 SDK (`8.0.x`), and Inno Setup 6/7 (for installer compilation).

```powershell
dotnet restore NEXUS-CLEAN.sln
dotnet build NEXUS-CLEAN.sln -c Release
dotnet test NEXUS-CLEAN.sln -c Release --no-build
.\installer\build-release.ps1
```

---

## Developer

- **Name**: Eng. Dhiaa Abdulrahman Al-Hmiri
- **Role**: IT Engineer | Software Developer | Graphic Designer
- **GitHub**: [@En-Dhiaa](https://github.com/En-Dhiaa)
- **Portfolio**: [https://en-dhiaa.surge.sh/#](https://en-dhiaa.surge.sh/#)
- **Location**: Sana'a, Republic of Yemen

## License

Released under the [MIT License](LICENSE).
