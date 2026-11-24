using GalgameManager.Helpers;
using Microsoft.UI.Xaml.Media;
using Serilog.Events;
using Windows.UI;

namespace GalgameManager.ViewModels;

/// <summary>日志流列表一行的视觉档位，供 XAML 的转换器分色。</summary>
public enum ConsoleEntryAppearance
{
    /// <summary>命令回显（输入 / 输出 / 错误），与日志级别无关。</summary>
    Command,

    /// <summary>Verbose / Debug。</summary>
    Debug,

    /// <summary>Information。</summary>
    Info,

    /// <summary>Warning。</summary>
    Warning,

    /// <summary>Error / Fatal。</summary>
    Error,
}

/// <summary>
/// 日志流列表的一行。<br/>
/// 把 <see cref="ConsoleLogEntry"/> 的展示字段（时间戳、级别标签、视觉档位）预先算好打平出来：
/// 一行数据要同时按 <c>Level</c> 和 <c>Kind</c> 决定颜色，而 XAML 的一个绑定只有一个源，
/// 不预先算就得靠 MultiBinding 或多参数转换器，反而更绕。<br/>
/// 颜色取一套在明暗主题下都可读的固定色板（与 <c>PlayTypeHelper.ToColor</c> 同一策略），
/// 不做主题资源查找——控制台是排障页，信息密度优先于跟随主题。
/// </summary>
public sealed class ConsoleListItem
{
    public ConsoleLogEntry Entry { get; }

    public long Sequence => Entry.Sequence;
    public string Message => Entry.Message;
    public string? Exception => Entry.Exception;

    /// <summary>
    /// 本地时间戳 <c>HH:mm:ss.fff</c>。<br/>
    /// 之所以在 <see cref="Create"/> 里一次算成字符串而不是让 XAML 绑
    /// <see cref="ConsoleLogEntry.Timestamp"/> 再套转换器：<see cref="ConsoleLogEntry"/> 是不可变
    /// record，渲染一次就定型，提前算好还能让虚拟化复用行时零开销。<br/>
    /// 带毫秒是刻意的——排查「两条日志谁先谁后」时，秒级精度经常分不出来。
    /// </summary>
    public string Timestamp { get; }

    /// <summary>行首的级别/种类标签，固定 3 字符，保证等宽对齐。</summary>
    public string Tag { get; }

    public ConsoleEntryAppearance Appearance { get; }

    /// <summary>行首标签与整行正文共用的画刷，工厂里一次算好，绑定层只读属性。</summary>
    public SolidColorBrush Brush { get; }

    private ConsoleListItem(ConsoleLogEntry entry, string timestamp, string tag,
        ConsoleEntryAppearance appearance)
    {
        Entry = entry;
        Timestamp = timestamp;
        Tag = tag;
        Appearance = appearance;
        Brush = new SolidColorBrush(appearance switch
        {
            ConsoleEntryAppearance.Command => Color.FromArgb(0xFF, 0x4E, 0xC9, 0xB0),
            ConsoleEntryAppearance.Debug => Color.FromArgb(0xFF, 0x8C, 0x8C, 0x8C),
            ConsoleEntryAppearance.Warning => Color.FromArgb(0xFF, 0xE5, 0xC0, 0x7B),
            ConsoleEntryAppearance.Error => Color.FromArgb(0xFF, 0xE0, 0x6C, 0x75),
            _ => Color.FromArgb(0xFF, 0xD4, 0xD4, 0xD4),
        });
    }

    public static ConsoleListItem Create(ConsoleLogEntry entry)
    {
        ConsoleEntryAppearance appearance;
        string tag;
        if (entry.Kind != ConsoleEntryKind.Log)
        {
            appearance = ConsoleEntryAppearance.Command;
            tag = entry.Kind switch
            {
                ConsoleEntryKind.CommandInput => "IN ",
                ConsoleEntryKind.CommandOutput => "OUT",
                _ => "ERR",
            };
        }
        else
        {
            switch (entry.Level)
            {
                case LogEventLevel.Verbose:
                case LogEventLevel.Debug:
                    appearance = ConsoleEntryAppearance.Debug;
                    tag = "DBG";
                    break;
                case LogEventLevel.Warning:
                    appearance = ConsoleEntryAppearance.Warning;
                    tag = "WRN";
                    break;
                case LogEventLevel.Error:
                case LogEventLevel.Fatal:
                    appearance = ConsoleEntryAppearance.Error;
                    tag = "ERR";
                    break;
                default:
                    appearance = ConsoleEntryAppearance.Info;
                    tag = "INF";
                    break;
            }
        }

        return new ConsoleListItem(entry, entry.Timestamp.ToString("HH:mm:ss.fff"), tag, appearance);
    }
}
