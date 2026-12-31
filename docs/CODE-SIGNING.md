# Code Signing & Windows SmartScreen Guide

## Current Release Status

`NEXUS CLEAN v1.0.0` is published **unsigned** (no commercial Authenticode certificate was provided during this release build).

## SmartScreen Implications for Users

When downloading and running an unsigned Windows installer or executable:
- Windows Defender SmartScreen may display *"Windows protected your PC"*.
- Users should **verify the SHA-256 checksum** against `SHA256SUMS.txt` from the official GitHub Release (`https://github.com/En-Dhiaa/NEXUS-CLEAN/releases`) before clicking **More info → Run anyway**.

## Preparing for Authenticode Signing

The installer script (`installer/NexusClean.iss`) and release pipeline are pre-structured for `signtool.exe`:

1. Obtain an OV or EV Code Signing certificate (`.pfx` or hardware token/cloud HSM).
2. Set GitHub Secrets (never commit certificates or passwords!):
   - `CODESIGN_PFX_BASE64`
   - `CODESIGN_PASSWORD`
3. Sign binaries prior to compiling Inno Setup:
   ```powershell
   signtool.exe sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 `
     dist\publish-x64\NexusClean.App.exe dist\publish-x64\NexusClean.Elevator.exe
   ```
4. Uncomment the `SignTool` directive in `installer/NexusClean.iss` and re-run `installer/build-release.ps1` to automatically sign `NEXUS-CLEAN-Setup-x64.exe` and recalculate `SHA256SUMS.txt`.
