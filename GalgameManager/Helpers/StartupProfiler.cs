using System.Diagnostics;
using System.Text;

namespace GalgameManager.Helpers;

/// <summary>
/// 轻量冷启动阶段计时器：仅在环境变量 POTATOVN_STARTUP_PROFILE=1 时采集并落盘，日常启动零开销。
/// </summary>
internal static class StartupProfiler
{
    private static readonly bool Enabled =
        string.Equals(Environment.GetEnvironmentVariable("POTATOVN_STARTUP_PROFILE"), "1", StringComparison.Ordinal);

    private static readonly long StartTimestamp = Stopwatch.GetTimestamp();
    private static readonly object Lock = new();
    private static readonly List<(string Stage, double ElapsedMs)> Marks = new(32);
    private static bool _flushed;

    public static void Mark(string stage)
    {
        if (!Enabled) return;
        double ms = Stopwatch.GetElapsedTime(StartTimestamp).TotalMilliseconds;
        lock (Lock)
            Marks.Add((stage, ms));
    }

    public static void Flush(string label)
    {
        if (!Enabled) return;
        List<(string Stage, double ElapsedMs)> snapshot;
        lock (Lock)
        {
            if (_flushed) return;
            _flushed = true;
            snapshot = [.. Marks];
        }

        try
        {
            string? outputPath = Environment.GetEnvironmentVariable("POTATOVN_STARTUP_PROFILE_PATH");
            if (string.IsNullOrWhiteSpace(outputPath))
                outputPath = Path.Combine(AppStoragePaths.LocalDataPath, "Logs", "startup_profile.log");
            string? dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            StringBuilder sb = new();
            sb.AppendLine($"=== Startup Profile ({label}) @ {DateTimeOffset.Now:O} ===");
            double prev = 0;
            foreach ((string stage, double elapsed) in snapshot)
            {
                sb.AppendLine($"{elapsed,8:F1} ms  (+{elapsed - prev,7:F1} ms)  {stage}");
                prev = elapsed;
            }
            File.AppendAllText(outputPath, sb.ToString(), Encoding.UTF8);
        }
        catch
        {
            // 诊断输出失败不能影响正常启动。
        }
    }
}
