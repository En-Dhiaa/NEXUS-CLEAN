# NEXUS CLEAN — Architecture Guide

## Layer Separation

| Project | Responsibility |
| --- | --- |
| `NexusClean.Domain` | Pure models, enums, interfaces, SHA-256/byte formatting utilities, and `AsyncPauseTokenSource`. Zero UI or Windows dependencies. |
| `NexusClean.Application` | Business engines: Health Score calculator, Smart Clean, Deep Clean, Duplicate Finder, Deep Uninstaller, Drop Zone, Disk Analyzer, Large Files, Empty Folders, Privacy Cleaner, and Scheduled Maintenance. |
| `NexusClean.Windows` | Windows API P/Invoke (`NativeMethods`), `SafetyPathValidator`, `RegistrySafetyValidator`, Shell/Recycle Bin/Secure Erase, Telemetry & Storage Health, Registry 32/64-bit, Installed Apps (Registry + MSI + MSIX), Startup Manager (`WinVerifyTrust`), Task Scheduler, and `ElevationService`. |
| `NexusClean.Infrastructure` | Rolling structured file logger (`.log` + `.jsonl`), SQLite persistence (`nexusclean.db` in WAL mode), atomic JSON settings store, SHA-256 backup vault, QuestPDF & CSV report exporter, and GitHub Releases updater. |
| `NexusClean.Elevator` | Minimal elevated helper process (`requireAdministrator`) invoked solely via `ElevationService` with strict JSON IPC and independent safety re-validation. |
| `NexusClean.App` | Native WPF desktop UI (`asInvoker`, `PerMonitorV2` DPI), custom **NexusUI** Dark/Light theme system, English LTR / Arabic RTL localization, custom visuals (Health Gauge, Radar Scanner, Squarified TreeMap), system tray integration, and all 16 ViewModels & Views. |

## Local Storage Layout (`%LocalAppData%\NexusClean\`)

- `settings.json` — atomic JSON settings (preserved across installer upgrades & uninstalls)
- `Data\nexusclean.db` — SQLite WAL database (`activity_history`, `backup_records`, `restore_records`, `scheduled_tasks`, `app_metrics`)
- `Backups\<operationId>\` — `.reg` exports, file copies, and `manifest-*.json` with SHA-256 hashes
- `Logs\` — daily rolling `.log` and structured `.jsonl` diagnostic logs (30-day retention)
- `Temp\` — transient elevated job IPC JSON files
- `Updates\` — downloaded & checksum-verified update packages
