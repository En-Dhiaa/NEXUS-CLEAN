using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Infrastructure.Logging;

public sealed class NexusStructuredFileLoggerProvider : ILoggerProvider, ILogReaderService
{
    private readonly ConcurrentDictionary<string, NexusFileLogger> _loggers = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _writeLock = new();
    private readonly string _logsDir;
    private readonly Func<bool> _jsonEnabled;

    public string LogsDirectory => _logsDir;

    public NexusStructuredFileLoggerProvider(string? logsDir = null, Func<bool>? jsonEnabled = null)
    {
        _logsDir = logsDir ?? AppPaths.LogsDir;
        _jsonEnabled = jsonEnabled ?? (() => true);
        Directory.CreateDirectory(_logsDir);
        PruneOldLogs();
    }

    public ILogger CreateLogger(string categoryName)
        => _loggers.GetOrAdd(categoryName, name => new NexusFileLogger(name, this));

    internal void WriteEntry(LogLevel level, string category, EventId eventId, string message, Exception? ex)
    {
        var now = DateTimeOffset.UtcNow;
        var dateTag = now.ToString("yyyyMMdd");
        var textLine = $"[{now:yyyy-MM-dd HH:mm:ss.fff}Z] [{level}] [{category}] {message}" +
                       (ex != null ? $" | EX: {ex.GetType().Name}: {ex.Message}" : string.Empty);

        var entry = new StructuredLogEntry
        {
            Timestamp = now,
            Level = level.ToString(),
            Category = category,
            Message = message,
            Exception = ex != null ? $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}" : string.Empty
        };

        lock (_writeLock)
        {
            try
            {
                var logFile = Path.Combine(_logsDir, $"nexus-clean-{dateTag}.log");
                File.AppendAllText(logFile, textLine + Environment.NewLine, Encoding.UTF8);

                if (_jsonEnabled())
                {
                    var jsonFile = Path.Combine(_logsDir, $"nexus-clean-{dateTag}.jsonl");
                    var json = JsonSerializer.Serialize(entry);
                    File.AppendAllText(jsonFile, json + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    public async Task<List<StructuredLogEntry>> ReadRecentLogsAsync(int maxEntries = 400, string? levelFilter = null, CancellationToken ct = default)
    {
        var results = new List<StructuredLogEntry>();
        try
        {
            var files = Directory.EnumerateFiles(_logsDir, "nexus-clean-*.jsonl")
                .OrderByDescending(f => f)
                .Take(7)
                .ToList();

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                string[] lines;
                lock (_writeLock)
                {
                    lines = File.ReadAllLines(file, Encoding.UTF8);
                }

                for (var i = lines.Length - 1; i >= 0; i--)
                {
                    var line = lines[i];
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        var item = JsonSerializer.Deserialize<StructuredLogEntry>(line);
                        if (item == null) continue;
                        if (!string.IsNullOrWhiteSpace(levelFilter) &&
                            !levelFilter.Equals("All", StringComparison.OrdinalIgnoreCase) &&
                            !item.Level.Equals(levelFilter, StringComparison.OrdinalIgnoreCase))
                            continue;
                        results.Add(item);
                        if (results.Count >= maxEntries) return results;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return await Task.FromResult(results);
    }

    private void PruneOldLogs()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-30);
            foreach (var file in Directory.EnumerateFiles(_logsDir, "nexus-clean-*.*"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch { }
            }
        }
        catch { }
    }

    public void Dispose() => _loggers.Clear();

    private sealed class NexusFileLogger(string category, NexusStructuredFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            provider.WriteEntry(logLevel, category, eventId, formatter(state, exception), exception);
        }
    }
}
