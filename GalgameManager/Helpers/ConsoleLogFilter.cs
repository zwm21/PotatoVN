using Serilog.Events;

namespace GalgameManager.Helpers;

/// <summary>
/// 控制台日志流的筛选逻辑。纯静态函数、零 WinRT / <c>App</c> 依赖。<br/>
/// <b>硬规则：命令回显豁免日志级别筛选</b>——即使用户把级别切到 <c>Fatal</c>，
/// 命令输入/输出/错误也必须可见，否则命令打完看不到结果，控制台等于残废。
/// </summary>
public static class ConsoleLogFilter
{
    /// <summary>
    /// 判断单条记录是否匹配当前筛选条件。<br/>
    /// </summary>
    /// <param name="entry">待判断的记录</param>
    /// <param name="minLevel">最低日志级别；<c>null</c> 表示不限级别</param>
    /// <param name="keyword">关键词；<c>null</c> / 空 / 纯空白表示不限关键词</param>
    public static bool Matches(ConsoleLogEntry entry, LogEventLevel? minLevel, string? keyword)
    {
        if (entry.Kind != ConsoleEntryKind.Log) return KeywordMatches(entry, keyword);

        if (minLevel is { } level && entry.Level < level) return false;
        return KeywordMatches(entry, keyword);
    }

    /// <summary>
    /// 从源序列里筛出匹配项，保持原顺序。<br/>
    /// 入参出参都是普通 <see cref="IReadOnlyList{T}"/> / <see cref="List{T}"/>，
    /// 不涉及任何 WinRT 投影集合，因此可以安全使用 LINQ。
    /// </summary>
    public static List<ConsoleLogEntry> Filter(IReadOnlyList<ConsoleLogEntry> source,
        LogEventLevel? minLevel, string? keyword)
    {
        List<ConsoleLogEntry> result = [];
        if (source is null) return result;
        for (var i = 0; i < source.Count; i++)
            if (Matches(source[i], minLevel, keyword))
                result.Add(source[i]);
        return result;
    }

    /// <summary>
    /// 关键词匹配：大小写不敏感，同时匹配 <see cref="ConsoleLogEntry.Message"/> 与
    /// <see cref="ConsoleLogEntry.Exception"/>（异常栈也是排查时最常搜的内容）。
    /// </summary>
    private static bool KeywordMatches(ConsoleLogEntry entry, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        string needle = keyword.Trim();
        if (needle.Length == 0) return true;
        return (entry.Message is not null && entry.Message.Contains(needle, StringComparison.OrdinalIgnoreCase))
               || (entry.Exception is not null && entry.Exception.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }
}
