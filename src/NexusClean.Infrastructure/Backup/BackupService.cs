using System.Text.Json;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Infrastructure.Backup;

public sealed class BackupService : IBackupService
{
    private readonly IHistoryRepository _repository;
    private readonly IWindowsRegistryService _registry;
    private readonly IElevationService _elevation;
    private readonly string _backupRoot;

    public string BackupRootDirectory => _backupRoot;

    public BackupService(
        IHistoryRepository repository,
        IWindowsRegistryService registry,
        IElevationService elevation,
        string? backupRoot = null)
    {
        _repository = repository;
        _registry = registry;
        _elevation = elevation;
        _backupRoot = backupRoot ?? AppPaths.BackupsDir;
        Directory.CreateDirectory(_backupRoot);
    }

    public async Task<BackupRecord?> BackupRegistryKeyAsync(
        string operationId,
        string description,
        RegistryHiveKind hive,
        RegistryViewKind view,
        string subKeyPath,
        CancellationToken ct = default)
    {
        if (!_registry.KeyExists(hive, view, subKeyPath))
            return null;

        var opDir = Path.Combine(_backupRoot, operationId);
        Directory.CreateDirectory(opDir);
        var id = Guid.NewGuid().ToString("N");
        var regFile = Path.Combine(opDir, $"reg-{id}.reg");

        var ok = await _registry.ExportKeyAsync(hive, view, subKeyPath, regFile, ct);
        if (!ok || !File.Exists(regFile)) return null;

        var hash = await HashHelper.ComputeSha256Async(regFile, ct);
        var hiveName = hive == RegistryHiveKind.Hklm ? "HKLM" : "HKCU";
        var record = new BackupRecord
        {
            Id = id,
            OperationId = operationId,
            BackupType = BackupType.RegistryKey,
            Description = description,
            OriginalPath = $"{hiveName}\\{subKeyPath}",
            BackupFilePath = regFile,
            Sha256Hash = hash,
            SizeBytes = new FileInfo(regFile).Length,
            RequiresElevation = hive == RegistryHiveKind.Hklm,
            CreatedAt = DateTimeOffset.UtcNow,
            IntegrityStatus = BackupIntegrityStatus.Verified
        };

        await WriteManifestAsync(opDir, record, ct);
        await _repository.AddBackupAsync(record, ct);
        return record;
    }

    public async Task<BackupRecord?> BackupFileAsync(
        string operationId,
        string description,
        string filePath,
        CancellationToken ct = default)
    {
        if (!File.Exists(filePath)) return null;

        var opDir = Path.Combine(_backupRoot, operationId);
        Directory.CreateDirectory(opDir);
        var id = Guid.NewGuid().ToString("N");
        var dest = Path.Combine(opDir, $"file-{id}{Path.GetExtension(filePath)}");
        File.Copy(filePath, dest, overwrite: true);

        var hash = await HashHelper.ComputeSha256Async(dest, ct);
        var record = new BackupRecord
        {
            Id = id,
            OperationId = operationId,
            BackupType = BackupType.FileCopy,
            Description = description,
            OriginalPath = filePath,
            BackupFilePath = dest,
            Sha256Hash = hash,
            SizeBytes = new FileInfo(dest).Length,
            RequiresElevation = false,
            CreatedAt = DateTimeOffset.UtcNow,
            IntegrityStatus = BackupIntegrityStatus.Verified
        };

        await WriteManifestAsync(opDir, record, ct);
        await _repository.AddBackupAsync(record, ct);
        return record;
    }

    public async Task<BackupRecord?> RecordExternalRestorePointAsync(string operationId, string description)
    {
        var record = new BackupRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            OperationId = operationId,
            BackupType = BackupType.RestorePointReference,
            Description = description,
            OriginalPath = "Windows System Restore",
            BackupFilePath = string.Empty,
            Sha256Hash = string.Empty,
            SizeBytes = 0,
            RequiresElevation = true,
            CreatedAt = DateTimeOffset.UtcNow,
            IntegrityStatus = BackupIntegrityStatus.ExternalRestorePoint
        };
        await _repository.AddBackupAsync(record);
        return record;
    }

    public async Task<BackupIntegrityStatus> VerifyIntegrityAsync(string backupId, CancellationToken ct = default)
    {
        var record = await _repository.GetBackupAsync(backupId, ct);
        if (record == null) return BackupIntegrityStatus.Missing;
        if (record.BackupType == BackupType.RestorePointReference)
            return BackupIntegrityStatus.ExternalRestorePoint;

        if (string.IsNullOrWhiteSpace(record.BackupFilePath) || !File.Exists(record.BackupFilePath))
        {
            record.IntegrityStatus = BackupIntegrityStatus.Missing;
            await _repository.UpdateBackupAsync(record, ct);
            return BackupIntegrityStatus.Missing;
        }

        var actualHash = await HashHelper.ComputeSha256Async(record.BackupFilePath, ct);
        record.IntegrityStatus = string.Equals(actualHash, record.Sha256Hash, StringComparison.OrdinalIgnoreCase)
            ? BackupIntegrityStatus.Verified
            : BackupIntegrityStatus.Corrupted;
        await _repository.UpdateBackupAsync(record, ct);
        return record.IntegrityStatus;
    }

    public async Task<RestoreRecord> RestoreAsync(string backupId, CancellationToken ct = default)
    {
        var record = await _repository.GetBackupAsync(backupId, ct);
        if (record == null)
            return new RestoreRecord { BackupId = backupId, Succeeded = false, Message = "Backup record not found." };

        if (record.BackupType == BackupType.RestorePointReference)
            return new RestoreRecord
            {
                BackupId = backupId,
                Description = record.Description,
                OriginalPath = record.OriginalPath,
                Succeeded = false,
                Message = "System Restore Points must be restored through Windows System Restore (rstrui.exe)."
            };

        var integrity = await VerifyIntegrityAsync(backupId, ct);
        if (integrity != BackupIntegrityStatus.Verified)
        {
            var fail = new RestoreRecord
            {
                BackupId = backupId,
                Description = record.Description,
                OriginalPath = record.OriginalPath,
                Succeeded = false,
                Message = $"Restore aborted: backup integrity check failed ({integrity})."
            };
            await _repository.AddRestoreAsync(fail, ct);
            return fail;
        }

        bool ok = false;
        string msg;

        if (record.BackupType == BackupType.RegistryKey)
        {
            if (record.RequiresElevation && !_elevation.IsCurrentProcessElevated)
            {
                var elevRes = await _elevation.ExecuteElevatedJobAsync(new ElevatedJobRequest
                {
                    Action = ElevatedActionType.ImportRegistryFile,
                    RegFileToImport = record.BackupFilePath
                }, ct);
                ok = elevRes.Succeeded;
                msg = ok ? "Registry key restored via elevated helper." : elevRes.Message;
            }
            else
            {
                ok = await _registry.ImportRegFileAsync(record.BackupFilePath, ct);
                msg = ok ? "Registry key restored successfully." : "reg.exe import failed.";
            }
        }
        else if (record.BackupType == BackupType.FileCopy)
        {
            try
            {
                var dir = Path.GetDirectoryName(record.OriginalPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Copy(record.BackupFilePath, record.OriginalPath, overwrite: true);
                ok = true;
                msg = "File restored to original path.";
            }
            catch (Exception ex)
            {
                ok = false;
                msg = $"File restore failed: {ex.Message}";
            }
        }
        else
        {
            msg = "Unsupported backup type.";
        }

        if (ok)
        {
            record.IsRestored = true;
            record.RestoredAt = DateTimeOffset.UtcNow;
            await _repository.UpdateBackupAsync(record, ct);
        }

        var restore = new RestoreRecord
        {
            BackupId = backupId,
            Description = record.Description,
            OriginalPath = record.OriginalPath,
            Succeeded = ok,
            Message = msg,
            RestoredAt = DateTimeOffset.UtcNow
        };
        await _repository.AddRestoreAsync(restore, ct);
        await _repository.AddActivityAsync(new ActivityHistoryEntry
        {
            OperationType = OperationType.BackupRestore,
            Title = $"Restore: {record.Description}",
            ItemsAffected = ok ? 1 : 0,
            ErrorCount = ok ? 0 : 1,
            Succeeded = ok,
            Summary = msg
        }, ct);
        return restore;
    }

    public async Task<List<BackupRecord>> GetBackupsAsync(CancellationToken ct = default)
        => await _repository.GetBackupsAsync(ct);

    public async Task<List<RestoreRecord>> GetRestoresAsync(CancellationToken ct = default)
        => await _repository.GetRestoresAsync(ct);

    public async Task<int> PruneExpiredBackupsAsync(int retentionDays, CancellationToken ct = default)
    {
        if (retentionDays <= 0) return 0;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);
        var backups = await _repository.GetBackupsAsync(ct);
        int removed = 0;
        foreach (var b in backups.Where(x => x.CreatedAt < cutoff))
        {
            if (await DeleteBackupAsync(b.Id, ct)) removed++;
        }
        return removed;
    }

    public async Task<bool> DeleteBackupAsync(string backupId, CancellationToken ct = default)
    {
        var record = await _repository.GetBackupAsync(backupId, ct);
        if (record == null) return false;
        try
        {
            if (!string.IsNullOrWhiteSpace(record.BackupFilePath) && File.Exists(record.BackupFilePath))
                File.Delete(record.BackupFilePath);
            await _repository.DeleteBackupRecordAsync(backupId, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task WriteManifestAsync(string opDir, BackupRecord record, CancellationToken ct)
    {
        var manifestPath = Path.Combine(opDir, $"manifest-{record.Id}.json");
        var json = JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(manifestPath, json, ct);
    }
}
