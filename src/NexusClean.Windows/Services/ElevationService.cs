using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using NexusClean.Domain.Interfaces;
using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Windows.Services;

public sealed class ElevationService : IElevationService
{
    private readonly ISystemTelemetryService _telemetry;

    public ElevationService(ISystemTelemetryService telemetry)
    {
        _telemetry = telemetry;
    }

    public bool IsCurrentProcessElevated => _telemetry.IsProcessElevated();

    public string HelperExecutablePath => Path.Combine(AppContext.BaseDirectory, "NexusClean.Elevator.exe");

    public bool IsHelperAvailable => File.Exists(HelperExecutablePath);

    public async Task<ElevatedJobResult> ExecuteElevatedJobAsync(ElevatedJobRequest request, CancellationToken ct = default)
    {
        if (!IsHelperAvailable)
        {
            return new ElevatedJobResult
            {
                JobId = request.JobId,
                Succeeded = false,
                Message = "Elevated helper binary (NexusClean.Elevator.exe) was not found alongside the application."
            };
        }

        AppPaths.EnsureAllDirectories();
        var jobPath = Path.Combine(AppPaths.TempDir, $"job-{request.JobId}.json");
        var resultPath = Path.Combine(AppPaths.TempDir, $"job-{request.JobId}.result.json");

        try
        {
            var json = JsonSerializer.Serialize(request, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(jobPath, json, ct);

            var psi = new ProcessStartInfo(HelperExecutablePath, $"--job \"{jobPath}\"")
            {
                UseShellExecute = true,
                Verb = IsCurrentProcessElevated ? string.Empty : "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                return new ElevatedJobResult
                {
                    JobId = request.JobId,
                    Succeeded = false,
                    Message = "Could not start elevated helper process."
                };
            }

            await proc.WaitForExitAsync(ct);

            if (File.Exists(resultPath))
            {
                var resJson = await File.ReadAllTextAsync(resultPath, ct);
                var parsed = JsonSerializer.Deserialize<ElevatedJobResult>(resJson);
                if (parsed != null) return parsed;
            }

            return new ElevatedJobResult
            {
                JobId = request.JobId,
                Succeeded = proc.ExitCode == 0,
                Message = proc.ExitCode == 0 ? "Elevated operation completed." : $"Elevated helper exited with code {proc.ExitCode}."
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ElevatedJobResult
            {
                JobId = request.JobId,
                Succeeded = false,
                CancelledByUser = true,
                Message = "Administrator elevation was cancelled by the user."
            };
        }
        catch (Exception ex)
        {
            return new ElevatedJobResult
            {
                JobId = request.JobId,
                Succeeded = false,
                Message = $"Elevation failed: {ex.Message}"
            };
        }
        finally
        {
            try { if (File.Exists(jobPath)) File.Delete(jobPath); } catch { }
            try { if (File.Exists(resultPath)) File.Delete(resultPath); } catch { }
        }
    }
}
