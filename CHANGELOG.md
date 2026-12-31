# Changelog

All notable changes to **NEXUS CLEAN** are documented in this file.

## [1.0.0] - 2026-12-31

### Added
- Complete Clean Architecture solution (`Domain`, `Application`, `Windows`, `Infrastructure`, `Elevator`, `App`, `UnitTests`, `IntegrationTests`).
- All 16 native WPF screens with bespoke **NexusUI** Dark/Light Fluent + Glassmorphism design system and full **English (LTR) / Arabic (RTL)** localization.
- Smart Clean, Deep Clean, and Privacy Cleaner engines with strict safety exclusions and on-demand UAC elevation via `NexusClean.Elevator.exe`.
- 4-stage Duplicate File Finder (Size → Partial Hash → Full SHA-256 → NTFS file identity hard-link dedup) with Smart Select and image preview.
- Deep Uninstaller with standard and forced uninstall flows, identity-verified leftover scanning, and mandatory SHA-256 verified `.reg` backup before deletion.
- Drop Zone — Deep Delete supporting Recycle Bin, Permanent Delete, and optional Secure Erase with honest SSD/NVMe limitation notice.
- Disk Analyzer with interactive squarified treemap, drill-down navigation, extension distribution, and PDF/CSV export (QuestPDF).
- Large Files Finder, Empty Folder Finder, Startup Manager with live `WinVerifyTrust` digital signature verification, Restore Center, Scheduled Maintenance, Reports & Structured JSONL Logs, Settings, GitHub Releases SHA-256-verified update checker, and About Developer screen.
- Self-contained Windows x64 Inno Setup installer (`NEXUS-CLEAN-Setup-x64.exe`), portable archive (`NEXUS-CLEAN-Portable-x64.zip`), and `SHA256SUMS.txt`.
- Comprehensive isolated unit, integration, security, and headless WPF GUI self-test suites.
