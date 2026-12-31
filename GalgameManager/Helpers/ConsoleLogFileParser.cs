using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Serilog.Events;

namespace GalgameManager.Helpers;

/// <summary>日志目录中的一个历史滚动日志文件。</summary>
/// <param name="Path">完整路径</param>
/// <param name="Name">文件名（如 <c>log20261231.txt</c>）</param>
/// <param name="SizeBytes">文件大小（字节）</param>
/// <param name="LastWriteTime">最后写入时间（本地时间）</param>
public sealed record ConsoleLogFileInfo(string Path, string Name, long SizeBytes, DateTime LastWriteTime);

/// <summary>
/// 历史滚动日志文件的纯托管解析器。零 WinRT、零反射。<br/>
/// 支持 Serilog 默认格式 <c>yyyy-MM-dd HH:mm:ss.fff ±HH:mm [LVL] 消息</c>，
/// 兼容无时区偏移变体与 <c>VRB</c>/<c>DBG</c>/<c>INF</c>/<c>WRN</c>/<c>ERR</c>/<c>FTL</c> 标签；
/// 后续非时间戳开头的续行归入上一条记录（异常堆栈或跨行消息）。<br/>
/// 读取时使用 <see cref="FileShare.ReadWrite"/>，避免当天仍在写入的
/// <c>logYYYYMMDD.txt</c> 被独占而报 <c>IOException</c>；并限制尾部最多
/// <see cref="MaxEntries"/> 条 / <see cref="MaxBytes"/> 字节，防止超大日志卡死或 OOM。
/// </summary>
public static class ConsoleLogFileParser
{
    public const int MaxEntries = 5000;
    public const long MaxBytes = 10 * 1024 * 1024;

    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff";

    private static readonly Regex ExceptionStartRegex = new(
        @"^\s*(?:[A-Za-z_][A-Za-z0-9_]*\.)*[A-Za-z_][A-Za-z0-9_]*(?:Exception|Error)(?:\s*:|\s*$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex StackFrameRegex = new(
        @"^\s+at\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// 列出 <paramref name="directory"/>（默认 <see cref="ConsolePaths.GetLogDirectory(string?)"/>）
    /// 下的 <c>log*.txt</c>，按文件名倒序（同名再按修改时间倒序）。
    /// </summary>
    public static IReadOnlyList<ConsoleLogFileInfo> ListLogFiles(string? directory = null)
    {
        string dir = directory ?? ConsolePaths.GetLogDirectory();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return [];

        List<ConsoleLogFileInfo> result = [];
        try
        {
            foreach (string path in Directory.EnumerateFiles(dir, "log*.txt"))
            {
                try
                {
                    FileInfo info = new(path);
                    if (!info.Exists) continue;
                    if (!info.Name.StartsWith("log", StringComparison.OrdinalIgnoreCase) ||
                        !info.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(new ConsoleLogFileInfo(info.FullName, info.Name, info.Length, info.LastWriteTime));
                }
                catch
                {
                    // 单个文件在枚举期间被删除/锁定不影响其余文件。
                }
            }
        }
        catch
        {
            return [];
        }

        result.Sort((a, b) =>
        {
            int byName = string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : b.LastWriteTime.CompareTo(a.LastWriteTime);
        });
        return result;
    }

    /// <summary>
    /// 读取并解析一个日志文件。文件不存在、不可读或为空时返回空列表，不抛异常。
    /// </summary>
    public static IReadOnlyList<ConsoleLogEntry> ReadFile(string path, int maxEntries = MaxEntries,
        long maxBytes = MaxBytes)
    {
        if (string.IsNullOrWhiteSpace(path) || maxEntries <= 0) return [];
        try
        {
            if (!File.Exists(path)) return [];
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            long length = stream.Length;
            long start = maxBytes > 0 && length > maxBytes ? length - maxBytes : 0;
            if (start > 0) stream.Seek(start, SeekOrigin.Begin);
            using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: start == 0);
            if (start > 0) reader.ReadLine(); // 丢弃从文件中间切出来的半行
            return ParseLines(ReadLines(reader), maxEntries);
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// 解析若干行文本；只保留尾部最多 <paramref name="maxEntries"/> 条记录。
    /// 首条记录之前无法识别的行直接忽略，记录之间的坏行按续行处理，绝不抛异常。
    /// </summary>
    public static IReadOnlyList<ConsoleLogEntry> ParseLines(IEnumerable<string> lines, int maxEntries = MaxEntries)
    {
        if (lines is null || maxEntries <= 0) return [];

        Queue<ParsedEntry> queue = new();
        PendingRecord? current = null;
        foreach (string raw in lines)
        {
            string line = (raw ?? string.Empty).TrimEnd('\r');
            if (TryParseHeader(line, out DateTime timestamp, out LogEventLevel level, out string message))
            {
                Flush(current, queue, maxEntries);
                current = new PendingRecord(timestamp, level, message);
            }
            else if (current is not null)
            {
                current.Continuation.Add(line);
            }
        }
        Flush(current, queue, maxEntries);

        List<ConsoleLogEntry> result = new(queue.Count);
        long sequence = 1;
        foreach (ParsedEntry entry in queue)
        {
            result.Add(new ConsoleLogEntry(sequence++, entry.Timestamp, entry.Level,
                ConsoleEntryKind.Log, entry.Message, entry.Exception));
        }
        return result;
    }

    private static IEnumerable<string> ReadLines(StreamReader reader)
    {
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }

    private static void Flush(PendingRecord? current, Queue<ParsedEntry> queue, int maxEntries)
    {
        if (current is null) return;

        while (current.Continuation.Count > 0 && string.IsNullOrEmpty(current.Continuation[^1]))
            current.Continuation.RemoveAt(current.Continuation.Count - 1);

        string message = current.Message;
        string? exception = null;
        if (current.Continuation.Count > 0)
        {
            if (LooksLikeException(current.Continuation))
            {
                exception = string.Join("\n", current.Continuation);
            }
            else
            {
                string continuation = string.Join("\n", current.Continuation);
                message = message.Length == 0 ? continuation : message + "\n" + continuation;
            }
        }

        queue.Enqueue(new ParsedEntry(current.Timestamp, current.Level, message, exception));
        while (queue.Count > maxEntries) queue.Dequeue();
    }

    private static bool TryParseHeader(string line, out DateTime timestamp, out LogEventLevel level,
        out string message)
    {
        timestamp = default;
        level = default;
        message = string.Empty;
        if (line.Length < 24) return false;
        if (!DateTime.TryParseExact(line[..23], TimestampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out timestamp)) return false;
        if (line[23] != ' ') return false;

        int index = 24;
        if (index < line.Length && (line[index] == '+' || line[index] == '-'))
        {
            if (index + 6 > line.Length) return false;
            if (!char.IsAsciiDigit(line[index + 1]) || !char.IsAsciiDigit(line[index + 2]) ||
                line[index + 3] != ':' ||
                !char.IsAsciiDigit(line[index + 4]) || !char.IsAsciiDigit(line[index + 5]))
                return false;
            index += 6;
            if (index >= line.Length || line[index] != ' ') return false;
            index++;
        }
        else if (index < line.Length && line[index] == 'Z')
        {
            index++;
            if (index >= line.Length || line[index] != ' ') return false;
            index++;
        }

        if (index + 5 > line.Length || line[index] != '[' || line[index + 4] != ']') return false;
        if (!TryParseLevel(line.Substring(index + 1, 3), out level)) return false;
        index += 5;
        if (index < line.Length && line[index] == ' ') index++;
        message = index < line.Length ? line[index..] : string.Empty;
        return true;
    }

    private static bool TryParseLevel(string tag, out LogEventLevel level)
    {
        switch (tag.ToUpperInvariant())
        {
            case "VRB": level = LogEventLevel.Verbose; return true;
            case "DBG": level = LogEventLevel.Debug; return true;
            case "INF": level = LogEventLevel.Information; return true;
            case "WRN": level = LogEventLevel.Warning; return true;
            case "ERR": level = LogEventLevel.Error; return true;
            case "FTL": level = LogEventLevel.Fatal; return true;
            default: level = default; return false;
        }
    }

    private static bool LooksLikeException(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (StackFrameRegex.IsMatch(line)) return true;
            if (line.Contains(" ---> ", StringComparison.Ordinal)) return true;
            if (i == 0 && ExceptionStartRegex.IsMatch(line)) return true;
        }
        return false;
    }

    private sealed class PendingRecord(DateTime timestamp, LogEventLevel level, string message)
    {
        public DateTime Timestamp { get; } = timestamp;
        public LogEventLevel Level { get; } = level;
        public string Message { get; } = message;
        public List<string> Continuation { get; } = [];
    }

    private readonly record struct ParsedEntry(DateTime Timestamp, LogEventLevel Level, string Message,
        string? Exception);
}
