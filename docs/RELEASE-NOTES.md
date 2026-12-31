# NEXUS CLEAN v1.0.0 — Release Notes

**Release Date:** 2026-12-31  
**Target Platform:** Windows 10 / Windows 11 (64-bit, x64)  
**Runtime:** Self-contained .NET 8 LTS (no separate .NET installation required)  
**Developer:** Eng. Dhiaa Abdulrahman Al-Hmiri (`En-Dhiaa`)

## What's New in v1.0.0

Initial public release of **NEXUS CLEAN — Advanced Windows Care System**, delivering 16 complete native Windows desktop modules built on Clean Architecture:

- **Overview Dashboard** with live CPU/RAM/drive telemetry, storage health reporting, and transparent 100-point health score breakdown.
- **Smart Clean & Deep Clean** with safe Windows/browser/app cache scanning, pause/resume/cancel, Recycle Bin opt-in approval, and on-demand UAC helper elevation (`NexusClean.Elevator.exe`).
- **Duplicate File Finder** using size + partial hash + full SHA-256 verification and NTFS hard-link identity checks.
- **Deep Uninstaller** with standard and forced uninstall workflows, identity-verified leftover detection, and mandatory `.reg` backup before deletion.
- **DROP ZONE — DEEP DELETE** supporting Safe Delete, Permanent Delete, and optional Secure Erase (with SSD/NVMe limitation notice).
- **Disk Analyzer** featuring an interactive squarified treemap, drill-down view, extension distribution, and PDF/CSV export.
- **Large Files Finder, Empty Folder Finder, Startup Manager** (with live Authenticode verification), **Privacy Cleaner** (passwords never touched), **Restore Center** (SHA-256 verified backups & rollback), **Scheduled Maintenance**, **Reports & Structured JSONL Logs**, **Settings**, and **About Developer**.
- Full **English (LTR) & العربية (RTL)** bilingual UI and **Dark / Light / System** themes.

## Download Assets

- `NEXUS-CLEAN-Setup-x64.exe` — Windows installer (per-user non-admin or all-users admin, custom install folder, Start Menu & optional Desktop shortcuts, clean uninstall preserving user settings/backups).
- `NEXUS-CLEAN-Portable-x64.zip` — Portable archive (extract and run `NexusClean.App.exe`).
- `SHA256SUMS.txt` — SHA-256 integrity checksums for verifying downloads.
- `FINAL-QA-REPORT.md` — Complete test, security, installer QA, and transparency report.

## Authenticode / SmartScreen Notice

This community release is **not digitally signed** with a commercial Authenticode certificate. Windows SmartScreen may warn when running the installer. Verify the file hash against `SHA256SUMS.txt` before running:

```powershell
Get-FileHash .\NEXUS-CLEAN-Setup-x64.exe -Algorithm SHA256
```
