using System.Text;

namespace GalgameManager.Helpers;

/// <summary>诊断/导出文本需要的环境快照。</summary>
public sealed record ConsoleDiagnosticsContext(
    string Version,
    string Mode,
    string Os,
    string Runtime,
    string LogDir,
    string LogSource,
    string MinLevel,
    string Keyword,
    bool UseRegex,
    int EntryCount,
    ExternalCacheStats CoverCache,
    ExternalCacheStats PersonWorksCache);

/// <summary>
/// 控制台「复制诊断」与「导出 .log」共用的纯托管文本构造器。<br/>
/// 不负责脱敏——调用方统一走 <see cref="ConsoleFormatHelper.RedactUserPaths"/>，
/// 保证两条出口的脱敏规则一致。
/// </summary>
public static class ConsoleDiagnosticsTextBuilder
{
    public static string Build(IReadOnlyList<(ConsoleLogEntry Entry, int RepeatCount)> entries,
        ConsoleDiagnosticsContext context)
    {
        StringBuilder sb = new();
        sb.Append("Version: ").AppendLine(context.Version);
        sb.Append("Mode: ").AppendLine(context.Mode);
        sb.Append("OS: ").AppendLine(context.Os);
        sb.Append("Runtime: ").AppendLine(context.Runtime);
        sb.Append("LogDir: ").AppendLine(context.LogDir);
        sb.Append("LogSource: ").AppendLine(context.LogSource);
        sb.Append("Entries: ").AppendLine(context.EntryCount.ToString());
        sb.Append("MinLevel: ").AppendLine(context.MinLevel);
        sb.Append("Keyword: ").AppendLine(context.Keyword);
        sb.Append("Regex: ").AppendLine(context.UseRegex ? "True" : "False");
        sb.Append("CoverCache: ").Append(context.CoverCache.FileCount).Append(" files, ")
            .AppendLine(ConsoleFormatHelper.FormatFileSize(context.CoverCache.TotalBytes));
        sb.Append("PersonWorksCache: ").Append(context.PersonWorksCache.FileCount).Append(" files, ")
            .AppendLine(ConsoleFormatHelper.FormatFileSize(context.PersonWorksCache.TotalBytes));
        sb.AppendLine().AppendLine("=== Log ===");
        if (entries is null) return sb.ToString();
        for (var i = 0; i < entries.Count; i++)
        {
            (ConsoleLogEntry entry, int repeatCount) = entries[i];
            sb.Append(BuildEntry(entry, repeatCount));
        }
        return sb.ToString();
    }

    public static string BuildEntry(ConsoleLogEntry entry, int repeatCount)
    {
        StringBuilder sb = new();
        sb.Append('[').Append(entry.Sequence).Append("] ").Append(entry.Level).Append(' ')
            .Append(entry.Kind).Append(' ').Append(entry.Message);
        if (repeatCount > 1) sb.Append(" (×").Append(repeatCount).Append(')');
        sb.AppendLine();
        if (entry.Exception is not null) sb.AppendLine(entry.Exception);
        return sb.ToString();
    }
}
