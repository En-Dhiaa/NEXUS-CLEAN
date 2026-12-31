using NexusClean.Domain.Models;
using NexusClean.Domain.Utilities;

namespace NexusClean.Application.Services;

public static class HealthScoreCalculator
{
    public static HealthScoreReport Calculate(SystemSnapshot snapshot)
    {
        var factors = new List<HealthScoreFactor>();

        // 1. Storage Free Space (30 pts) — based on system drive (or overall) free %
        var sysDrive = snapshot.Drives.FirstOrDefault(d => d.IsSystemDrive) ?? snapshot.Drives.FirstOrDefault();
        var freePct = sysDrive != null && sysDrive.TotalBytes > 0
            ? sysDrive.FreeBytes * 100.0 / sysDrive.TotalBytes
            : 50.0;
        var storagePts = freePct switch
        {
            >= 25 => 30,
            >= 15 => 24,
            >= 10 => 16,
            >= 5 => 8,
            _ => 2
        };
        factors.Add(new HealthScoreFactor
        {
            Key = "Storage",
            Label = "Storage Headroom",
            Score = storagePts,
            MaxScore = 30,
            Detail = sysDrive != null
                ? $"{sysDrive.Name} has {freePct:0.0}% free ({ByteFormatter.Format(sysDrive.FreeBytes)})"
                : "No fixed drive data available"
        });

        // 2. Detected Junk Size (25 pts)
        var junkMb = snapshot.DetectedJunkBytes / (1024.0 * 1024.0);
        var junkPts = junkMb switch
        {
            <= 100 => 25,
            <= 500 => 21,
            <= 1500 => 15,
            <= 4000 => 9,
            _ => 4
        };
        factors.Add(new HealthScoreFactor
        {
            Key = "Junk",
            Label = "Temporary Clutter",
            Score = junkPts,
            MaxScore = 25,
            Detail = snapshot.LastScanAt.HasValue
                ? $"{ByteFormatter.Format(snapshot.DetectedJunkBytes)} detected on last scan"
                : "No scan performed yet — baseline score pending scan"
        });

        // 3. Startup Items Count (20 pts)
        var startupPts = snapshot.StartupAppsCount switch
        {
            <= 5 => 20,
            <= 10 => 16,
            <= 16 => 11,
            <= 24 => 6,
            _ => 2
        };
        factors.Add(new HealthScoreFactor
        {
            Key = "Startup",
            Label = "Startup Load",
            Score = startupPts,
            MaxScore = 20,
            Detail = $"{snapshot.StartupAppsCount} startup item(s) detected"
        });

        // 4. Memory Pressure (15 pts)
        var ramPts = snapshot.MemoryUsagePercent switch
        {
            <= 55 => 15,
            <= 72 => 12,
            <= 85 => 7,
            _ => 3
        };
        factors.Add(new HealthScoreFactor
        {
            Key = "Memory",
            Label = "Memory Availability",
            Score = ramPts,
            MaxScore = 15,
            Detail = $"{snapshot.MemoryUsagePercent:0.0}% RAM currently used"
        });

        // 5. Maintenance Recency (10 pts)
        var maintPts = 4;
        string maintDetail = "No cleanup recorded yet";
        if (snapshot.LastCleanAt.HasValue)
        {
            var days = (DateTimeOffset.UtcNow - snapshot.LastCleanAt.Value).TotalDays;
            maintPts = days switch
            {
                <= 7 => 10,
                <= 30 => 7,
                <= 90 => 4,
                _ => 2
            };
            maintDetail = $"Last cleanup {days:0} day(s) ago";
        }
        factors.Add(new HealthScoreFactor
        {
            Key = "Maintenance",
            Label = "Maintenance Recency",
            Score = maintPts,
            MaxScore = 10,
            Detail = maintDetail
        });

        var total = Math.Clamp(factors.Sum(f => f.Score), 0, 100);
        var grade = total switch
        {
            >= 85 => "Excellent",
            >= 70 => "Good",
            >= 50 => "Fair",
            _ => "NeedsAttention"
        };

        return new HealthScoreReport
        {
            TotalScore = total,
            GradeKey = grade,
            Factors = factors,
            MethodologyNote =
                "Transparent 100-point rubric: Storage Headroom (30), Temporary Clutter (25), Startup Load (20), Memory Availability (15), Maintenance Recency (10)."
        };
    }
}
