using Serilog.Events;

namespace GalgameManager.Helpers;

/// <summary>相邻且内容完全相同的日志折叠后的分组。</summary>
/// <param name="Entry">该组最新一条日志（时间戳/序号取最新）。</param>
/// <param name="Count">该组包含的日志条数。</param>
public readonly record struct ConsoleLogGroup(ConsoleLogEntry Entry, int Count);

/// <summary>
/// 连续相同日志折叠的纯托管逻辑。<br/>
/// 仅折叠 <see cref="ConsoleEntryKind.Log"/>，命令输入/输出永不折叠，保证交互回显真实。
/// </summary>
public static class ConsoleLogCompactor
{
    public static bool CanFold(ConsoleLogEntry previous, ConsoleLogEntry next) =>
        previous.Kind == ConsoleEntryKind.Log && next.Kind == ConsoleEntryKind.Log &&
        previous.Level == next.Level &&
        string.Equals(previous.Message, next.Message, StringComparison.Ordinal) &&
        string.Equals(previous.Exception, next.Exception, StringComparison.Ordinal);

    public static List<ConsoleLogGroup> Compact(IReadOnlyList<ConsoleLogEntry> entries)
    {
        List<ConsoleLogGroup> groups = [];
        if (entries is null || entries.Count == 0) return groups;

        ConsoleLogEntry representative = entries[0];
        var count = 1;
        for (var i = 1; i < entries.Count; i++)
        {
            ConsoleLogEntry current = entries[i];
            if (CanFold(representative, current))
            {
                representative = current;
                count++;
            }
            else
            {
                groups.Add(new ConsoleLogGroup(representative, count));
                representative = current;
                count = 1;
            }
        }
        groups.Add(new ConsoleLogGroup(representative, count));
        return groups;
    }
}

/// <summary>日志级别计数快照（仅统计 <see cref="ConsoleEntryKind.Log"/>）。</summary>
public readonly record struct ConsoleLevelCounts(int Debug, int Info, int Warning, int Error)
{
    public int Total => Debug + Info + Warning + Error;
}

/// <summary>各级别计数的纯托管统计与增量增减逻辑。</summary>
public static class ConsoleLogStats
{
    public static ConsoleLevelCounts Count(IReadOnlyList<ConsoleLogEntry> entries)
    {
        ConsoleLevelCounts counts = default;
        if (entries is null) return counts;
        for (var i = 0; i < entries.Count; i++)
            Add(ref counts, entries[i]);
        return counts;
    }

    public static void Add(ref ConsoleLevelCounts counts, ConsoleLogEntry entry)
    {
        if (entry.Kind != ConsoleEntryKind.Log) return;
        counts = entry.Level switch
        {
            LogEventLevel.Verbose or LogEventLevel.Debug => counts with { Debug = counts.Debug + 1 },
            LogEventLevel.Warning => counts with { Warning = counts.Warning + 1 },
            LogEventLevel.Error or LogEventLevel.Fatal => counts with { Error = counts.Error + 1 },
            _ => counts with { Info = counts.Info + 1 },
        };
    }

    public static void Subtract(ref ConsoleLevelCounts counts, ConsoleLogEntry entry)
    {
        if (entry.Kind != ConsoleEntryKind.Log) return;
        counts = entry.Level switch
        {
            LogEventLevel.Verbose or LogEventLevel.Debug => counts with { Debug = Math.Max(0, counts.Debug - 1) },
            LogEventLevel.Warning => counts with { Warning = Math.Max(0, counts.Warning - 1) },
            LogEventLevel.Error or LogEventLevel.Fatal => counts with { Error = Math.Max(0, counts.Error - 1) },
            _ => counts with { Info = Math.Max(0, counts.Info - 1) },
        };
    }
}
