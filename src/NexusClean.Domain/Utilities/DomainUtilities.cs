using System.Security.Cryptography;

namespace NexusClean.Domain.Utilities;

public static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Format(long bytes)
    {
        if (bytes <= 0) return "0 B";
        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024.0 && unitIndex < Units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }
        return unitIndex == 0 ? $"{bytes} B" : $"{value:0.##} {Units[unitIndex]}";
    }
}

public static class HashHelper
{
    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var stream = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 131072, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static async Task<string> ComputePartialSha256Async(string filePath, int sampleBytes = 4096, CancellationToken ct = default)
    {
        await using var stream = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: sampleBytes, useAsync: true);
        var length = stream.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[sampleBytes];

        var headRead = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(sampleBytes, length)), ct);
        if (headRead > 0) sha.AppendData(buffer, 0, headRead);

        if (length > sampleBytes * 2L)
        {
            stream.Seek(length / 2, SeekOrigin.Begin);
            var midRead = await stream.ReadAsync(buffer.AsMemory(0, sampleBytes), ct);
            if (midRead > 0) sha.AppendData(buffer, 0, midRead);
        }

        if (length > sampleBytes)
        {
            stream.Seek(Math.Max(0, length - sampleBytes), SeekOrigin.Begin);
            var tailRead = await stream.ReadAsync(buffer.AsMemory(0, sampleBytes), ct);
            if (tailRead > 0) sha.AppendData(buffer, 0, tailRead);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
}

public sealed class AsyncPauseTokenSource
{
    private readonly object _lock = new();
    private TaskCompletionSource<bool>? _paused;

    public bool IsPaused
    {
        get { lock (_lock) return _paused != null; }
    }

    public void Pause()
    {
        lock (_lock)
        {
            _paused ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void Resume()
    {
        TaskCompletionSource<bool>? tcs;
        lock (_lock)
        {
            tcs = _paused;
            _paused = null;
        }
        tcs?.TrySetResult(true);
    }

    public Task WaitWhilePausedAsync(CancellationToken ct)
    {
        Task<bool>? task;
        lock (_lock) task = _paused?.Task;
        if (task == null) return Task.CompletedTask;
        return task.WaitAsync(ct);
    }
}

public static class AppPaths
{
    public static string RootDataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusClean");

    public static string SettingsPath => Path.Combine(RootDataDir, "settings.json");
    public static string DataDir => Path.Combine(RootDataDir, "Data");
    public static string DatabasePath => Path.Combine(DataDir, "nexusclean.db");
    public static string LogsDir => Path.Combine(RootDataDir, "Logs");
    public static string BackupsDir => Path.Combine(RootDataDir, "Backups");
    public static string TempDir => Path.Combine(RootDataDir, "Temp");
    public static string UpdatesDir => Path.Combine(RootDataDir, "Updates");

    public static void EnsureAllDirectories()
    {
        Directory.CreateDirectory(RootDataDir);
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
        Directory.CreateDirectory(BackupsDir);
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(UpdatesDir);
    }
}
