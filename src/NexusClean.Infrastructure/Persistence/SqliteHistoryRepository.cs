using System.Text.Json;
using Microsoft.Data.Sqlite;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Infrastructure.Persistence;

public sealed class SqliteHistoryRepository : IHistoryRepository
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private bool _initialized;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public string DatabaseFilePath => _dbPath;

    public SqliteHistoryRepository(string? dbPath = null)
    {
        SQLitePCL.Batteries_V2.Init();
        _dbPath = dbPath ?? AppPaths.DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized) return;
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct);

            var sql = """
                PRAGMA journal_mode = WAL;
                PRAGMA busy_timeout = 5000;

                CREATE TABLE IF NOT EXISTS activity_history (
                    id TEXT PRIMARY KEY,
                    operation_type TEXT NOT NULL,
                    title TEXT NOT NULL,
                    items_affected INTEGER NOT NULL,
                    items_skipped INTEGER NOT NULL,
                    error_count INTEGER NOT NULL,
                    bytes_reclaimed INTEGER NOT NULL,
                    succeeded INTEGER NOT NULL,
                    summary TEXT NOT NULL,
                    occurred_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_activity_occurred ON activity_history(occurred_at DESC);

                CREATE TABLE IF NOT EXISTS backup_records (
                    id TEXT PRIMARY KEY,
                    operation_id TEXT NOT NULL,
                    backup_type TEXT NOT NULL,
                    description TEXT NOT NULL,
                    original_path TEXT NOT NULL,
                    backup_file_path TEXT NOT NULL,
                    sha256_hash TEXT NOT NULL,
                    size_bytes INTEGER NOT NULL,
                    requires_elevation INTEGER NOT NULL,
                    is_restored INTEGER NOT NULL,
                    created_at TEXT NOT NULL,
                    restored_at TEXT,
                    integrity_status TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS restore_records (
                    id TEXT PRIMARY KEY,
                    backup_id TEXT NOT NULL,
                    description TEXT NOT NULL,
                    original_path TEXT NOT NULL,
                    succeeded INTEGER NOT NULL,
                    message TEXT NOT NULL,
                    restored_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS scheduled_tasks (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    is_enabled INTEGER NOT NULL,
                    frequency TEXT NOT NULL,
                    time_of_day TEXT NOT NULL,
                    day_of_week TEXT NOT NULL,
                    day_of_month INTEGER NOT NULL,
                    categories_json TEXT NOT NULL,
                    last_run_at TEXT,
                    next_run_at TEXT,
                    last_run_status TEXT NOT NULL,
                    registered_in_windows INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS app_metrics (
                    metric_key TEXT PRIMARY KEY,
                    metric_value TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                """;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync(ct);
            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task AddActivityAsync(ActivityHistoryEntry entry, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO activity_history
            (id, operation_type, title, items_affected, items_skipped, error_count, bytes_reclaimed, succeeded, summary, occurred_at)
            VALUES ($id, $op, $title, $affected, $skipped, $errors, $bytes, $ok, $summary, $at);
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$op", entry.OperationType.ToString());
        cmd.Parameters.AddWithValue("$title", entry.Title);
        cmd.Parameters.AddWithValue("$affected", entry.ItemsAffected);
        cmd.Parameters.AddWithValue("$skipped", entry.ItemsSkipped);
        cmd.Parameters.AddWithValue("$errors", entry.ErrorCount);
        cmd.Parameters.AddWithValue("$bytes", entry.BytesReclaimed);
        cmd.Parameters.AddWithValue("$ok", entry.Succeeded ? 1 : 0);
        cmd.Parameters.AddWithValue("$summary", entry.Summary);
        cmd.Parameters.AddWithValue("$at", entry.OccurredAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<ActivityHistoryEntry>> GetActivitiesAsync(OperationType? filter = null, int limit = 500, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var list = new List<ActivityHistoryEntry>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = filter.HasValue
            ? "SELECT id, operation_type, title, items_affected, items_skipped, error_count, bytes_reclaimed, succeeded, summary, occurred_at FROM activity_history WHERE operation_type = $op ORDER BY occurred_at DESC LIMIT $lim;"
            : "SELECT id, operation_type, title, items_affected, items_skipped, error_count, bytes_reclaimed, succeeded, summary, occurred_at FROM activity_history ORDER BY occurred_at DESC LIMIT $lim;";
        if (filter.HasValue) cmd.Parameters.AddWithValue("$op", filter.Value.ToString());
        cmd.Parameters.AddWithValue("$lim", limit);

        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ActivityHistoryEntry
            {
                Id = r.GetString(0),
                OperationType = Enum.TryParse<OperationType>(r.GetString(1), out var op) ? op : OperationType.SmartClean,
                Title = r.GetString(2),
                ItemsAffected = r.GetInt32(3),
                ItemsSkipped = r.GetInt32(4),
                ErrorCount = r.GetInt32(5),
                BytesReclaimed = r.GetInt64(6),
                Succeeded = r.GetInt32(7) == 1,
                Summary = r.GetString(8),
                OccurredAt = DateTimeOffset.TryParse(r.GetString(9), out var dt) ? dt : DateTimeOffset.UtcNow
            });
        }
        return list;
    }

    public async Task AddBackupAsync(BackupRecord record, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO backup_records
            (id, operation_id, backup_type, description, original_path, backup_file_path, sha256_hash, size_bytes, requires_elevation, is_restored, created_at, restored_at, integrity_status)
            VALUES ($id, $opId, $type, $desc, $orig, $file, $hash, $size, $elev, $restored, $created, $restoredAt, $status);
            """;
        BindBackupParams(cmd, record);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task UpdateBackupAsync(BackupRecord record, CancellationToken ct = default)
        => AddBackupAsync(record, ct);

    private static void BindBackupParams(SqliteCommand cmd, BackupRecord record)
    {
        cmd.Parameters.AddWithValue("$id", record.Id);
        cmd.Parameters.AddWithValue("$opId", record.OperationId);
        cmd.Parameters.AddWithValue("$type", record.BackupType.ToString());
        cmd.Parameters.AddWithValue("$desc", record.Description);
        cmd.Parameters.AddWithValue("$orig", record.OriginalPath);
        cmd.Parameters.AddWithValue("$file", record.BackupFilePath);
        cmd.Parameters.AddWithValue("$hash", record.Sha256Hash);
        cmd.Parameters.AddWithValue("$size", record.SizeBytes);
        cmd.Parameters.AddWithValue("$elev", record.RequiresElevation ? 1 : 0);
        cmd.Parameters.AddWithValue("$restored", record.IsRestored ? 1 : 0);
        cmd.Parameters.AddWithValue("$created", record.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$restoredAt", record.RestoredAt?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$status", record.IntegrityStatus.ToString());
    }

    public async Task DeleteBackupRecordAsync(string id, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM backup_records WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<BackupRecord?> GetBackupAsync(string id, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, operation_id, backup_type, description, original_path, backup_file_path, sha256_hash, size_bytes, requires_elevation, is_restored, created_at, restored_at, integrity_status FROM backup_records WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadBackup(r) : null;
    }

    public async Task<List<BackupRecord>> GetBackupsAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var list = new List<BackupRecord>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, operation_id, backup_type, description, original_path, backup_file_path, sha256_hash, size_bytes, requires_elevation, is_restored, created_at, restored_at, integrity_status FROM backup_records ORDER BY created_at DESC;";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(ReadBackup(r));
        return list;
    }

    private static BackupRecord ReadBackup(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        OperationId = r.GetString(1),
        BackupType = Enum.TryParse<BackupType>(r.GetString(2), out var bt) ? bt : BackupType.FileCopy,
        Description = r.GetString(3),
        OriginalPath = r.GetString(4),
        BackupFilePath = r.GetString(5),
        Sha256Hash = r.GetString(6),
        SizeBytes = r.GetInt64(7),
        RequiresElevation = r.GetInt32(8) == 1,
        IsRestored = r.GetInt32(9) == 1,
        CreatedAt = DateTimeOffset.TryParse(r.GetString(10), out var cd) ? cd : DateTimeOffset.UtcNow,
        RestoredAt = !r.IsDBNull(11) && DateTimeOffset.TryParse(r.GetString(11), out var rd) ? rd : null,
        IntegrityStatus = Enum.TryParse<BackupIntegrityStatus>(r.GetString(12), out var st) ? st : BackupIntegrityStatus.Verified
    };

    public async Task AddRestoreAsync(RestoreRecord record, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO restore_records (id, backup_id, description, original_path, succeeded, message, restored_at)
            VALUES ($id, $bid, $desc, $orig, $ok, $msg, $at);
            """;
        cmd.Parameters.AddWithValue("$id", record.Id);
        cmd.Parameters.AddWithValue("$bid", record.BackupId);
        cmd.Parameters.AddWithValue("$desc", record.Description);
        cmd.Parameters.AddWithValue("$orig", record.OriginalPath);
        cmd.Parameters.AddWithValue("$ok", record.Succeeded ? 1 : 0);
        cmd.Parameters.AddWithValue("$msg", record.Message);
        cmd.Parameters.AddWithValue("$at", record.RestoredAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<RestoreRecord>> GetRestoresAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var list = new List<RestoreRecord>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, backup_id, description, original_path, succeeded, message, restored_at FROM restore_records ORDER BY restored_at DESC;";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new RestoreRecord
            {
                Id = r.GetString(0),
                BackupId = r.GetString(1),
                Description = r.GetString(2),
                OriginalPath = r.GetString(3),
                Succeeded = r.GetInt32(4) == 1,
                Message = r.GetString(5),
                RestoredAt = DateTimeOffset.TryParse(r.GetString(6), out var dt) ? dt : DateTimeOffset.UtcNow
            });
        }
        return list;
    }

    public async Task SaveScheduleAsync(ScheduledMaintenanceTask task, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO scheduled_tasks
            (id, name, is_enabled, frequency, time_of_day, day_of_week, day_of_month, categories_json, last_run_at, next_run_at, last_run_status, registered_in_windows)
            VALUES ($id, $name, $en, $freq, $tod, $dow, $dom, $cats, $last, $next, $status, $reg);
            """;
        cmd.Parameters.AddWithValue("$id", task.Id);
        cmd.Parameters.AddWithValue("$name", task.Name);
        cmd.Parameters.AddWithValue("$en", task.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$freq", task.Frequency.ToString());
        cmd.Parameters.AddWithValue("$tod", task.TimeOfDay.ToString());
        cmd.Parameters.AddWithValue("$dow", task.DayOfWeek.ToString());
        cmd.Parameters.AddWithValue("$dom", task.DayOfMonth);
        cmd.Parameters.AddWithValue("$cats", JsonSerializer.Serialize(task.Categories));
        cmd.Parameters.AddWithValue("$last", task.LastRunAt?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$next", task.NextRunAt?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$status", task.LastRunStatus);
        cmd.Parameters.AddWithValue("$reg", task.RegisteredInWindowsScheduler ? 1 : 0);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteScheduleAsync(string id, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM scheduled_tasks WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<ScheduledMaintenanceTask>> GetSchedulesAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var list = new List<ScheduledMaintenanceTask>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, is_enabled, frequency, time_of_day, day_of_week, day_of_month, categories_json, last_run_at, next_run_at, last_run_status, registered_in_windows FROM scheduled_tasks ORDER BY name;";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ScheduledMaintenanceTask
            {
                Id = r.GetString(0),
                Name = r.GetString(1),
                IsEnabled = r.GetInt32(2) == 1,
                Frequency = Enum.TryParse<ScheduleFrequency>(r.GetString(3), out var f) ? f : ScheduleFrequency.Weekly,
                TimeOfDay = TimeSpan.TryParse(r.GetString(4), out var ts) ? ts : new TimeSpan(9, 0, 0),
                DayOfWeek = Enum.TryParse<DayOfWeek>(r.GetString(5), out var dw) ? dw : DayOfWeek.Sunday,
                DayOfMonth = r.GetInt32(6),
                Categories = JsonSerializer.Deserialize<List<CleanCategoryType>>(r.GetString(7)) ?? [],
                LastRunAt = !r.IsDBNull(8) && DateTimeOffset.TryParse(r.GetString(8), out var lr) ? lr : null,
                NextRunAt = !r.IsDBNull(9) && DateTimeOffset.TryParse(r.GetString(9), out var nr) ? nr : null,
                LastRunStatus = r.GetString(10),
                RegisteredInWindowsScheduler = r.GetInt32(11) == 1
            });
        }
        return list;
    }

    public async Task SetMetricAsync(string key, string value, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO app_metrics (metric_key, metric_value, updated_at) VALUES ($k, $v, $u);";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<string?> GetMetricAsync(string key, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT metric_value FROM app_metrics WHERE metric_key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result?.ToString();
    }

    public Task<long> GetDatabaseSizeBytesAsync(CancellationToken ct = default)
        => Task.FromResult(File.Exists(_dbPath) ? new FileInfo(_dbPath).Length : 0L);

    public async Task CompactDatabaseAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "VACUUM;";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task ClearHistoryAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM activity_history;";
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
