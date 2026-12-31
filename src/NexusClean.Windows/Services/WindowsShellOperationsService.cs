using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using NexusClean.Domain.Interfaces;
using NexusClean.Windows.Native;

namespace NexusClean.Windows.Services;

public sealed class WindowsShellOperationsService : IShellOperationsService
{
    public (long Bytes, long ItemCount) QueryRecycleBin()
    {
        try
        {
            var info = new NativeMethods.SHQUERYRBINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>()
            };
            var hr = NativeMethods.SHQueryRecycleBinW(null, ref info);
            return hr == 0 ? (Math.Max(0, info.i64Size), Math.Max(0, info.i64NumItems)) : (0, 0);
        }
        catch
        {
            return (0, 0);
        }
    }

    public bool EmptyRecycleBin(bool showConfirmation = false)
    {
        try
        {
            var flags = NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND;
            if (!showConfirmation) flags |= NativeMethods.SHERB_NOCONFIRMATION;
            var hr = NativeMethods.SHEmptyRecycleBinW(IntPtr.Zero, null, flags);
            // 0 = S_OK, -2147418113 (0x8000FFFF) = already empty
            return hr == 0 || unchecked((uint)hr) == 0x8000FFFF;
        }
        catch
        {
            return false;
        }
    }

    public bool MoveToRecycleBin(string path, out string error)
    {
        error = string.Empty;
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                error = "Target does not exist.";
                return false;
            }

            var op = new NativeMethods.SHFILEOPSTRUCTW
            {
                wFunc = NativeMethods.FO_DELETE,
                pFrom = path + "\0\0",
                fFlags = NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION |
                         NativeMethods.FOF_SILENT | NativeMethods.FOF_NOERRORUI
            };
            var result = NativeMethods.SHFileOperationW(ref op);
            if (result != 0 || op.fAnyOperationsAborted)
            {
                error = op.fAnyOperationsAborted ? "Operation aborted." : $"Recycle Bin move failed (code {result}).";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool DeletePermanently(string path, bool isDirectory, out string error)
    {
        error = string.Empty;
        try
        {
            if (isDirectory)
            {
                if (!Directory.Exists(path)) return true;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    error = "Refusing to traverse symbolic link or junction directory.";
                    return false;
                }

                // Clear read-only flags on immediate children safely without following reparse points
                DeleteDirectorySafe(new DirectoryInfo(path));
                return true;
            }
            else
            {
                if (!File.Exists(path)) return true;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    error = "Refusing to delete symbolic link target.";
                    return false;
                }
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                File.Delete(path);
                return true;
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void DeleteDirectorySafe(DirectoryInfo dir)
    {
        foreach (var file in dir.EnumerateFiles())
        {
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if ((file.Attributes & FileAttributes.ReadOnly) != 0)
                file.Attributes &= ~FileAttributes.ReadOnly;
            file.Delete();
        }
        foreach (var sub in dir.EnumerateDirectories())
        {
            if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                // Unlink junction itself without recursing into its target
                sub.Delete(recursive: false);
                continue;
            }
            DeleteDirectorySafe(sub);
        }
        if ((dir.Attributes & FileAttributes.ReadOnly) != 0)
            dir.Attributes &= ~FileAttributes.ReadOnly;
        dir.Delete(recursive: false);
    }

    public bool SecureEraseFile(string path, int passes, out string error)
    {
        error = string.Empty;
        try
        {
            if (!File.Exists(path))
            {
                error = "File does not exist.";
                return false;
            }
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                error = "Refusing to overwrite symbolic link.";
                return false;
            }
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);

            var clampedPasses = Math.Clamp(passes, 1, 3);
            var info = new FileInfo(path);
            var length = info.Length;
            var buffer = new byte[65536];

            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                for (var p = 0; p < clampedPasses; p++)
                {
                    fs.Position = 0;
                    long remaining = length;
                    while (remaining > 0)
                    {
                        var chunk = (int)Math.Min(buffer.Length, remaining);
                        if (p == 0 && clampedPasses == 1)
                            RandomNumberGenerator.Fill(buffer.AsSpan(0, chunk));
                        else if (p == clampedPasses - 1)
                            Array.Clear(buffer, 0, chunk);
                        else
                            RandomNumberGenerator.Fill(buffer.AsSpan(0, chunk));
                        fs.Write(buffer, 0, chunk);
                        remaining -= chunk;
                    }
                    fs.Flush(flushToDisk: true);
                }
                fs.SetLength(0);
            }

            // Rename before deleting to obscure filename metadata in directory entry
            var dir = Path.GetDirectoryName(path) ?? string.Empty;
            var scrambled = Path.Combine(dir, $".nx-{Guid.NewGuid():N}.tmp");
            File.Move(path, scrambled);
            File.Delete(scrambled);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public void RevealInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void ShowFileProperties(string path)
    {
        try
        {
            var sei = new NativeMethods.SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.SHELLEXECUTEINFO>(),
                lpVerb = "properties",
                lpFile = path,
                nShow = NativeMethods.SW_SHOW,
                fMask = NativeMethods.SEE_MASK_INVOKEIDLIST
            };
            NativeMethods.ShellExecuteExW(ref sei);
        }
        catch { }
    }

    public string? ResolveShortcutTarget(string lnkPath)
    {
        try
        {
            if (!lnkPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(lnkPath))
                return null;
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return null;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            string target = shortcut.TargetPath;
            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
    }

    public string GetFileIdentity(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (NativeMethods.GetFileInformationByHandle(fs.SafeFileHandle, out var info))
            {
                var fileIndex = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
                return $"{info.VolumeSerialNumber:X8}:{fileIndex:X16}";
            }
        }
        catch { }
        return string.Empty;
    }

    public bool IsFileInUse(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }
}
