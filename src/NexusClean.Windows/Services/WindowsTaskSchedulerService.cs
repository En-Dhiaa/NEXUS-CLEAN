using System.Diagnostics;
using NexusClean.Domain.Enums;
using NexusClean.Domain.Models;

namespace NexusClean.Windows.Services;

public sealed class WindowsTaskSchedulerService
{
    private const string TaskFolder = "NexusClean";

    public async Task<bool> RegisterOrUpdateTaskAsync(ScheduledMaintenanceTask task, string exePath, CancellationToken ct = default)
    {
        if (!task.IsEnabled)
            return await DeleteTaskAsync(task.Id, ct);

        var taskName = $"\\{TaskFolder}\\{task.Id}";
        var schedule = task.Frequency switch
        {
            ScheduleFrequency.Daily => "/sc DAILY",
            ScheduleFrequency.Weekly => $"/sc WEEKLY /d {ToSchTasksDay(task.DayOfWeek)}",
            ScheduleFrequency.Monthly => $"/sc MONTHLY /d {Math.Clamp(task.DayOfMonth, 1, 28)}",
            _ => "/sc WEEKLY"
        };
        var startTime = $"{task.TimeOfDay.Hours:00}:{task.TimeOfDay.Minutes:00}";
        var args = $"/create /tn \"{taskName}\" /tr \"\\\"{exePath}\\\" --scheduled-task {task.Id}\" {schedule} /st {startTime} /f";

        return await RunSchTasksAsync(args, ct);
    }

    public Task<bool> DeleteTaskAsync(string taskId, CancellationToken ct = default)
        => RunSchTasksAsync($"/delete /tn \"\\{TaskFolder}\\{taskId}\" /f", ct);

    private static async Task<bool> RunSchTasksAsync(string arguments, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string ToSchTasksDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "MON",
        DayOfWeek.Tuesday => "TUE",
        DayOfWeek.Wednesday => "WED",
        DayOfWeek.Thursday => "THU",
        DayOfWeek.Friday => "FRI",
        DayOfWeek.Saturday => "SAT",
        _ => "SUN"
    };
}
