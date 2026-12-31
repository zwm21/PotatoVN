using System.Text;

namespace GalgameManager.Helpers;

/// <summary>
/// 控制台日志流一行的视觉档位。<br/>
/// 之所以把命令回显拆成 <see cref="CommandInput"/> / <see cref="CommandOutput"/> 两档而不是
/// 合成一档「Command」：三者语义完全不同——用户敲进去的、程序返回的、以及执行失败的。
/// 合成一档的后果是实机上 <c>IN</c>/<c>OUT</c>/<c>ERR</c> 三种标签共用一个颜色，
/// 命令打错时用户看不出哪一行是报错。<br/>
/// <b>命令报错没有独立档位，而是与日志的 <see cref="Error"/> 共用</b>：命令执行失败和
/// 日志报错对用户是同一件事（「出错了」），理应同色。若给命令错误单独一档，就会出现
/// 两个都叫 <c>ERR</c> 的标签却不同色的双标状态。
/// </summary>
public enum ConsoleEntryAppearance
{
    /// <summary>用户输入的命令原文（回显）。</summary>
    CommandInput,

    /// <summary>命令的标准输出。</summary>
    CommandOutput,

    /// <summary>Verbose / Debug。</summary>
    Debug,

    /// <summary>Information。</summary>
    Info,

    /// <summary>Warning。</summary>
    Warning,

    /// <summary>Error / Fatal，以及命令执行失败——三者语义一致，统一红色。</summary>
    Error,
}

/// <summary>
/// 控制台页面专用的纯托管格式化辅助。<br/>
/// 刻意与 <see cref="PlayTimeSummaryHelper"/> 分开：那一个面向「累计游玩分钟数」，
/// 语义是整分钟 + <c>TimeAsHour</c> 用户偏好；这里是「墙钟计时」与「文件体积」，
/// 前者要求秒级跳动、后者要求小数精度，混在一起只会让两边的调用方互相踩。<br/>
/// 本文件内的所有方法都<b>零 WinRT / 零 <c>App</c> / 零 <c>SolidColorBrush</c> 依赖</b>，
/// 单测可在没有 WinAppSDK bootstrap 的进程里直接跑——配色映射放在这里而不是
/// <c>ConsoleListItem</c> 里，就是为了让「哪个标签配哪个档位」这条规则可被单测覆盖。
/// </summary>
public static class ConsoleFormatHelper
{
    /// <summary>行首标签的固定宽度（字符数）。等宽字体下保证多行竖向对齐。</summary>
    public const int TagWidth = 3;

    /// <summary>
    /// 把一条日志/命令回显解析成「行首标签 + 视觉档位」。<br/>
    /// 纯函数、无副作用，是 <c>ConsoleListItem</c> 与单测共用的唯一真相源。<br/>
    /// 映射规则：<br/>
    /// · <see cref="ConsoleEntryKind.CommandInput"/> → <c>("IN ", CommandInput)</c><br/>
    /// · <see cref="ConsoleEntryKind.CommandOutput"/> → <c>("OUT", CommandOutput)</c><br/>
    /// · <see cref="ConsoleEntryKind.CommandError"/> → <c>("ERR", Error)</c>
    ///   （与日志 <see cref="Serilog.Events.LogEventLevel.Error"/> / <c>Fatal</c> 同一档同一标签）<br/>
    /// · 日志按 <c>Level</c> 映射：Verbose/Debug → <c>("DBG", Debug)</c>、
    ///   Information → <c>("INF", Info)</c>、Warning → <c>("WRN", Warning)</c>、
    ///   Error/Fatal → <c>("ERR", Error)</c>。
    /// </summary>
    public static (string Tag, ConsoleEntryAppearance Appearance) ResolveAppearance(ConsoleLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.Kind != ConsoleEntryKind.Log)
        {
            return entry.Kind switch
            {
                ConsoleEntryKind.CommandInput => ("IN ", ConsoleEntryAppearance.CommandInput),
                ConsoleEntryKind.CommandOutput => ("OUT", ConsoleEntryAppearance.CommandOutput),
                // 命令执行失败与日志报错语义一致：同档（Error → 红）同标签（"ERR"）
                _ => ("ERR", ConsoleEntryAppearance.Error),
            };
        }

        return entry.Level switch
        {
            Serilog.Events.LogEventLevel.Verbose => ("DBG", ConsoleEntryAppearance.Debug),
            Serilog.Events.LogEventLevel.Debug => ("DBG", ConsoleEntryAppearance.Debug),
            Serilog.Events.LogEventLevel.Warning => ("WRN", ConsoleEntryAppearance.Warning),
            Serilog.Events.LogEventLevel.Error => ("ERR", ConsoleEntryAppearance.Error),
            Serilog.Events.LogEventLevel.Fatal => ("ERR", ConsoleEntryAppearance.Error),
            _ => ("INF", ConsoleEntryAppearance.Info),
        };
    }

    /// <summary>
    /// 把墙钟时间格式成 <c>HH:mm:ss</c>，小时不折成天数。<br/>
    /// 负值（系统时钟被回拨、或 <c>DateTime.Now - StartTime</c>出现负差）钳到
    /// <see cref="TimeSpan.Zero"/>——显示 <c>-00:00:01</c> 只会让人以为软件坏了。<br/>
    /// 超过 24 小时继续往上累加（<c>25:10:05</c>）而不是折成 <c>1d 01:10:05</c>：
    /// 控制台是排障页，用户要的是「这个进程到底跑了多久」，折成天数反而要多算一步。<br/>
    /// 之所以不能复用 <see cref="PlayTimeSummaryHelper.FormatDuration"/>：那个按整分钟取整，
    /// 一条要每秒跳一次的计时条会被它钉死在同一分钟上，肉眼看不出在走。
    /// </summary>
    public static string FormatWallClock(TimeSpan wallClock)
    {
        TimeSpan clamped = wallClock < TimeSpan.Zero ? TimeSpan.Zero : wallClock;
        // TotalHours 取整后补零到两位：25 小时显示 25，1 小时显示 01
        return $"{(int)clamped.TotalHours:00}:{clamped.Minutes:00}:{clamped.Seconds:00}";
    }

    /// <summary>
    /// 把字节数格式成人类可读的体积。<br/>
    /// 阈值：<c>&lt; 1 KiB</c> 显示 <c>X B</c>；<c>&lt; 1 MiB</c> 显示一位小数 <c>X.X KB</c>；
    /// 其余显示两位小数 <c>X.XX MB</c>。<br/>
    /// 存在的理由是原来的实现用整数除法 <c>bytes / (1024 * 1024)</c>，
    /// 一个几百 KB 的数据库会被截成 <c>0 MB</c>，看起来像文件不存在。
    /// </summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    /// <summary>
    /// 将诊断文本中的当前用户目录脱敏为 <c>&lt;USER&gt;</c>。<br/>
    /// 优先替换完整用户目录（如 <c>C:\Users\Alice</c>），再兜底替换
    /// <c>\Users\Alice</c> / <c>/Users/Alice</c> 与字面量 <c>%USERPROFILE%</c>。
    /// </summary>
    public static string RedactUserPaths(string text, string? userProfile, string? userName)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        string result = text;
        if (!string.IsNullOrWhiteSpace(userProfile))
            result = ReplaceWithBoundary(result, userProfile, "<USER>");
        if (!string.IsNullOrWhiteSpace(userName))
        {
            result = ReplaceWithBoundary(result, $"\\Users\\{userName}", "\\Users\\<USER>");
            result = ReplaceWithBoundary(result, $"/Users/{userName}", "/Users/<USER>");
        }
        result = result.Replace("%USERPROFILE%", "<USER>", StringComparison.OrdinalIgnoreCase);
        return result;
    }

    private static string ReplaceWithBoundary(string text, string token, string replacement)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token)) return text;
        StringBuilder? builder = null;
        var index = 0;
        while (index < text.Length)
        {
            int found = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0) break;
            int after = found + token.Length;
            if (!IsTokenBoundary(text, after))
            {
                index = after;
                continue;
            }
            builder ??= new StringBuilder(text.Length + 8);
            builder.Append(text, index, found - index);
            builder.Append(replacement);
            index = after;
        }
        if (builder is null) return text;
        builder.Append(text, index, text.Length - index);
        return builder.ToString();
    }

    private static bool IsTokenBoundary(string text, int index)
    {
        if (index >= text.Length) return true;
        char c = text[index];
        return c is '\\' or '/' or '"' or '\'' || char.IsWhiteSpace(c);
    }
}
