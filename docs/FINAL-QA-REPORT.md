# NEXUS CLEAN v1.0.0 — Final QA & Delivery Report

**Product:** NEXUS CLEAN — Advanced Windows Care System  
**Version:** `1.0.0` (Build `1.0.0.20261231`)  
**Target:** Windows 10 / Windows 11 (64-bit, `win-x64`, self-contained .NET 8 LTS)  
**Developer:** Eng. Dhiaa Abdulrahman Al-Hmiri (`En-Dhiaa`) — Sana'a, Republic of Yemen  
**Date:** 2026-12-31  
**GitHub Repository:** https://github.com/En-Dhiaa/NEXUS-CLEAN  
**GitHub Release:** https://github.com/En-Dhiaa/NEXUS-CLEAN/releases/tag/v1.0.0

---

## 1. Implemented Features (All 16 Modules)

| # | Module | Status | Implementation Summary |
| --- | --- | --- | --- |
| 1 | Overview | Complete | Live CPU %, RAM, fixed drives, OS version (`RtlGetVersion`), storage health (Windows Storage Management API with honest fallback), transparent 100-point Health Score + breakdown, One-Click Maintenance. |
| 2 | Smart Clean | Complete | Scans `%TEMP%`, `Windows\Temp`, crash dumps, WER, diagnostic logs, thumbnail cache, optional Recycle Bin (unchecked by default), Windows Update & Delivery Optimization caches (UAC on-demand), Chrome/Edge/Firefox, Office, Adobe, dev tools, desktop apps. Pause/Resume/Cancel + RadarScanner. |
| 3 | Deep Clean | Complete | DirectX/GPU shader caches, Store app temp caches, browser service workers, setup/Panther logs, stale prefetch (>30 days), and optional custom junk pattern folder scan. |
| 4 | Duplicate File Finder | Complete | 4-stage engine (size → partial hash → full streaming SHA-256 → NTFS hard-link file identity). Non-locking image preview, Smart Select, Select All Except Original, sort, pause/resume/cancel, never auto-selects all copies. |
| 5 | Deep Uninstaller | Complete | 64/32-bit HKLM/HKCU Uninstall registry, MSI, and MSIX/Store detection. Standard Uninstall backs up uninstall key, optional System Restore Point, launches official uninstaller, scans identity-verified leftovers. Forced Uninstall accepts `.exe`, `.lnk`, folder, or name. Mandatory `.reg` backup before removal. |
| 6 | DROP ZONE — DEEP DELETE | Complete | Drag & drop files, folders, and shortcuts. Modes: Safe Delete (Recycle Bin), Permanent Delete, Secure Erase (1–3 pass overwrite with honest SSD/NVMe disclaimer). Blocks protected system paths, running app, drive roots, and reparse points. |
| 7 | Disk Analyzer | Complete | Interactive squarified treemap with drill-down, largest folders, largest files, extension distribution, Explorer reveal, CSV & QuestPDF exports. |
| 8 | Large Files Finder | Complete | Configurable size threshold scanner, never auto-deletes, Recycle Bin removal. |
| 9 | Startup Manager | Complete | HKCU/HKLM Run (64/32) & Startup folders, live `WinVerifyTrust` digital signature check, protected Windows/security guard, `StartupApproved` enable/disable. |
| 10 | Privacy Cleaner | Complete | Recent files, Jump Lists, browser history with active-browser warning. Cookies/sessions isolated as unchecked opt-in with explicit warnings. Passwords never touched. |
| 11 | Empty Folder Finder | Complete | Safe recursive empty-folder scanner & removal respecting protected paths and reparse points. |
| 12 | Restore Center | Complete | Dedicated SHA-256 verified backup vault (`%LocalAppData%\NexusClean\Backups\`), integrity verification, one-click restore, restore history, manual System Restore Point creation. |
| 13 | Scheduled Maintenance | Complete | Daily/Weekly/Monthly schedules persisted in SQLite, synced with Windows Task Scheduler (`\NexusClean\`), plus in-app `BackgroundService`. |
| 14 | Reports & Activity Logs | Complete | SQLite activity history, daily `.log` + structured `.jsonl` logs, real **QuestPDF** & UTF-8 BOM **CSV** exports. |
| 15 | Settings | Complete | General (including `StartWithWindows` Run key), Dark/Light/System theme, Accent color, Animation intensity, Layout density, live **English (LTR) ↔ العربية (RTL)**, exclusions, min file age, SQLite compact/reset, GitHub Releases updater with mandatory SHA-256 check. |
| 16 | About Developer | Complete | Developer profile card, GitHub/portfolio/repo/releases links, version/build metadata, update check, contact placeholder, open-source licenses. |

---

## 2. Transparent Substitutions, Not Implemented & Known Limitations

- **Offline NuGet Cache Substitutions:** Because `api.nuget.org` was unreachable during the build environment (TCP timeout while GitHub remained accessible), the application uses the verified locally cached Microsoft/OSS packages (`Microsoft.Extensions.Hosting`, `Microsoft.Extensions.Logging`, `Microsoft.Data.Sqlite.Core`, `SQLitePCLRaw.bundle_e_sqlite3`, `QuestPDF`, `xUnit`) together with three lightweight first-party zero-dependency components instead of uncached `WPF-UI`, `CommunityToolkit.Mvvm`, and `Serilog`:
  - **NexusUI Design System** (pure WPF XAML Fluent + Glassmorphism Dark/Light/RTL templates)
  - **NexusClean.App.Mvvm** (`ObservableObject`, `RelayCommand`, `AsyncRelayCommand`)
  - **NexusStructuredFileLoggerProvider** (rolling daily `.log` + structured `.jsonl` logger on `Microsoft.Extensions.Logging`)
- **Code Signing (Unsigned Release):** No Authenticode certificate was supplied; therefore `NEXUS-CLEAN-Setup-x64.exe` and executables are **unsigned**. Windows SmartScreen may show a warning until signed. The installer script (`installer/NexusClean.iss`) and `docs/CODE-SIGNING.md` are prepared for `SignTool`.
- **Host Reboot Test:** Reboot persistence was verified via Windows Registry Run / ARP registration rather than rebooting the build host mid-session.
- **Physical Disk Health (SMART):** Queried via `MSFT_PhysicalDisk` (Windows Storage Management API); displays an honest `"Unavailable"` message when Windows permissions or hardware deny access.
- **Secure Erase on SSDs:** Clearly discloses that software overwriting cannot guarantee unrecoverability on SSD/NVMe wear-leveled storage.
- **Architecture:** Windows x64 (`win-x64`). ARM64 was intentionally excluded pending ARM64 dependency verification.
- **GitHub Actions Workflow Scope:** The current `gh` OAuth token holds `gist`, `read:org`, `repo` (without `workflow` scope), so the release workflow YAML is committed at [`docs/ci/release.yml`](ci/release.yml). To activate automated tag-triggered GitHub Actions releases, run `gh auth refresh -s workflow`, move `docs/ci/release.yml` to `.github/workflows/release.yml`, and push.

---

## 3. Automated Test & QA Results

### Build Verification
- `dotnet build NEXUS-CLEAN.sln -c Release`: **Succeeded — 0 Warnings, 0 Errors** (all 8 projects).

### Automated Tests (`dotnet test NEXUS-CLEAN.sln -c Release`)
- **Unit Tests (`NexusClean.UnitTests`):** **45 / 45 PASSED** (0 Failed, 0 Skipped, 35 ms)
  - Path safety validator (protected system dirs, drive roots, running app, traversal, raw devices, sensitive browser files, active downloads, user exclusions)
  - Registry safety validator (SYSTEM/SAM/SECURITY/Defender/Classes/Policies/Run blocked; valid vendor/uninstall keys allowed)
  - Health Score transparent 100-point rubric
  - Byte formatting & SemVer comparison
  - English/Arabic XAML localization 100% key parity & non-empty Arabic strings
- **Integration & Security Tests (`NexusClean.IntegrationTests`):** **10 / 10 PASSED** (0 Failed, 0 Skipped, 2 s) — *100% isolated in `%TEMP%\NexusClean_Test_*` and disposable `HKCU\Software\NexusClean_Test_*`*
  - Duplicate Finder SHA-256 detection, unique exclusion, original preservation, Smart Select, safe permanent deletion
  - Registry backup export (`.reg`) → delete → verify gone → SHA-256 integrity verify → restore → verify restored → tamper corruption detection
  - Drop Zone protected path blocking & isolated Secure Erase
  - NTFS junction/symlink non-traversal verification (`mklink /J`)
  - Locked file detection (`IsFileInUse`)
  - Real read-only installed application detection
  - Settings JSON persistence, SQLite history roundtrip, real QuestPDF `%PDF` generation, CSV export
  - Empty Folder scanner & safe removal
  - Shell `MoveToRecycleBin` on isolated temp file
  - Duplicate Finder `CancellationToken` handling

### Headless WPF GUI Self-Test
- `NexusClean.App.exe --self-test`: **EXIT 0 — `status: PASS`**
  - Instantiated all **16 Views**, `MainWindow`, and `MainViewModel`
  - Verified Dark + Light theme switching and English (`NEXUS CLEAN`) + Arabic (`نيكسوس كلين`) dictionaries
  - Verified SQLite database initialization

### Packaged Deliverables QA
| Check | Result |
| --- | --- |
| Portable ZIP extract & `--self-test` | **PASS** (`EXIT 0`) |
| Fresh non-admin silent install (`NEXUS-CLEAN-Setup-x64.exe /VERYSILENT /CURRENTUSER`) | **PASS** (`EXIT 0`) |
| Installed binaries (`NexusClean.App.exe`, `NexusClean.Elevator.exe`, `unins000.exe`) | **PASS** (all present) |
| Add/Remove Programs (`HKCU\...\Uninstall\{9B7E42B1-...}_is1`) | **PASS** (registered with name, version `1.0.0`, publisher) |
| Installed app `--self-test` | **PASS** (`EXIT 0`) |
| Upgrade install over existing directory & `settings.json` SHA-256 preservation | **PASS** (`SETTINGS_PRESERVED=True`) |
| Clean uninstallation & `settings.json` preservation | **PASS** (`DIR_REMOVED=True`, `SETTINGS_PRESERVED_AFTER_UNINSTALL=True`) |
| Reinstallation & final cleanup | **PASS** (`EXIT 0`, temp dir cleaned) |

---

## 4. Release Deliverables & SHA-256 Checksums

| File | Size | SHA-256 Checksum |
| --- | --- | --- |
| `dist/NEXUS-CLEAN-Setup-x64.exe` | 54.91 MB (`57,578,530` bytes) | `74f1d284a9b2d0e8392c7db46d3b4657a8f6d0ea5cfdd334ed552571f0a83d19` |
| `dist/NEXUS-CLEAN-Portable-x64.zip` | 77.55 MB (`81,316,480` bytes) | `b1a3c3c5afd6425530ec4b654a7e4ba5db91afcd848613e055935ab2943fbfec` |
| `dist/SHA256SUMS.txt` | 189 bytes | Contains both hashes above |
