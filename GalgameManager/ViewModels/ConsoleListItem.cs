using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GalgameManager.ViewModels;

/// <summary>
/// 日志流列表的一行。<br/>
/// 把 <see cref="ConsoleLogEntry"/> 的展示字段（时间戳、行首标签、视觉档位）预先算好打平出来：
/// 一行数据要同时按 <c>Level</c> 和 <c>Kind</c> 决定颜色，而 XAML 的一个绑定只有一个源，
/// 不预先算就得靠 MultiBinding 或多参数转换器，反而更绕。<br/>
/// <b>标签与档位的映射不在这里做</b>，而是委托给
/// <see cref="ConsoleFormatHelper.ResolveAppearance"/>——那是纯托管、零 WinRT 的，
/// 可以被单测直接覆盖；本类只负责把档位翻译成画刷（画刷是 WinUI 类型，进不了测试进程）。<br/>
/// 画刷按当前明/暗主题从静态色板取用并复用，避免 2,000 条日志创建 2,000 个画刷；
/// 主题切换时原地更新共享画刷的 <see cref="SolidColorBrush.Color"/>，已绑定的行会随之刷新。
/// </summary>
public sealed partial class ConsoleListItem : ObservableObject
{
    public ConsoleLogEntry Entry { get; private set; }

    public long Sequence => Entry.Sequence;
    public string Message => Entry.Message;
    public string? Exception => Entry.Exception;
    public bool HasException => !string.IsNullOrEmpty(Entry.Exception);

    /// <summary>异常摘要：只取第一行，折叠时作为次级单行预览，不撑满整屏。</summary>
    public string ExceptionSummary
    {
        get
        {
            string? exception = Entry.Exception;
            if (string.IsNullOrEmpty(exception)) return string.Empty;
            string trimmed = exception.Trim();
            int newline = trimmed.IndexOf('\n');
            return newline >= 0 ? trimmed[..newline].TrimEnd('\r') : trimmed;
        }
    }

    public string ExceptionDetail => Entry.Exception ?? string.Empty;

    /// <summary>
    /// 本地时间戳 <c>HH:mm:ss.fff</c>。<br/>
    /// 之所以在 <see cref="Create"/> 里一次算成字符串而不是让 XAML 绑
    /// <see cref="ConsoleLogEntry.Timestamp"/> 再套转换器：<see cref="ConsoleLogEntry"/> 是不可变
    /// record，渲染一次就定型，提前算好还能让虚拟化复用行时零开销。<br/>
    /// 带毫秒是刻意的——排查「两条日志谁先谁后」时，秒级精度经常分不出来。
    /// </summary>
    [ObservableProperty] private string _timestamp = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountBadge))]
    [NotifyPropertyChangedFor(nameof(RepeatBadgeVisibility))]
    private int _repeatCount = 1;

    public string CountBadge => "×" + RepeatCount;

    public Visibility RepeatBadgeVisibility => RepeatCount > 1 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>行首的级别/种类标签，固定 3 字符，保证等宽对齐。</summary>
    public string Tag { get; }

    public ConsoleEntryAppearance Appearance { get; }

    /// <summary>异常区域显隐：无异常时整块折叠。</summary>
    public Visibility ExceptionAreaVisibility => HasException ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>折叠状态下的异常摘要显隐。</summary>
    public Visibility ExceptionSummaryVisibility =>
        HasException && !IsExceptionExpanded ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>展开状态下的完整异常堆栈显隐。</summary>
    public Visibility ExceptionDetailVisibility =>
        HasException && IsExceptionExpanded ? Visibility.Visible : Visibility.Collapsed;

    public string ExceptionToggleText => IsExceptionExpanded
        ? "ConsolePage_Exception_Collapse".GetLocalized()
        : "ConsolePage_Exception_Expand".GetLocalized();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExceptionSummaryVisibility))]
    [NotifyPropertyChangedFor(nameof(ExceptionDetailVisibility))]
    [NotifyPropertyChangedFor(nameof(ExceptionToggleText))]
    private bool _isExceptionExpanded;

    /// <summary>行首标签与整行正文共用的画刷；来自按主题复用的静态色板。</summary>
    public SolidColorBrush Brush => ThemePalette.Get(Appearance);

    private ConsoleListItem(ConsoleLogEntry entry, string timestamp, string tag,
        ConsoleEntryAppearance appearance, int repeatCount)
    {
        Entry = entry;
        _timestamp = timestamp;
        Tag = tag;
        Appearance = appearance;
        _repeatCount = repeatCount;
    }

    public static ConsoleListItem Create(ConsoleLogEntry entry, int repeatCount = 1)
    {
        (string tag, ConsoleEntryAppearance appearance) = ConsoleFormatHelper.ResolveAppearance(entry);
        return new ConsoleListItem(entry, entry.Timestamp.ToString("HH:mm:ss.fff"), tag, appearance, repeatCount);
    }

    /// <summary>把一条相邻重复日志并入当前行：计数 +1，时间戳更新到最新。</summary>
    public void IncrementRepeat(ConsoleLogEntry latest)
    {
        Entry = latest;
        Timestamp = latest.Timestamp.ToString("HH:mm:ss.fff");
        RepeatCount++;
    }

    /// <summary>按页面当前实际主题切换静态色板；重复传入同一主题是幂等的。</summary>
    public static void ApplyTheme(ElementTheme theme) => ThemePalette.Apply(theme == ElementTheme.Light);

    [RelayCommand]
    private void ToggleException()
    {
        if (HasException) IsExceptionExpanded = !IsExceptionExpanded;
    }

    /// <summary>复制消息正文（不含时间戳/标签/异常）。</summary>
    public string BuildMessageText() => Entry.Message;

    /// <summary>复制完整条目：序号、级别、种类、消息与异常堆栈。</summary>
    public string BuildFullText()
    {
        StringBuilder sb = new();
        sb.Append('[').Append(Entry.Sequence).Append("] ").Append(Entry.Level).Append(' ')
            .Append(Entry.Kind).Append(' ').Append(Entry.Message);
        if (RepeatCount > 1) sb.Append(" (×").Append(RepeatCount).Append(')');
        sb.AppendLine();
        if (HasException) sb.AppendLine(Entry.Exception);
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 按明/暗主题缓存 6 个共享画刷。嵌套类保证测试进程不访问 <see cref="Brush"/> 时
    /// 不会提前构造 WinUI 画刷。
    /// </summary>
    private static class ThemePalette
    {
        private static readonly SolidColorBrush CommandInputBrush =
            new(ColorFor(ConsoleEntryAppearance.CommandInput, false));
        private static readonly SolidColorBrush CommandOutputBrush =
            new(ColorFor(ConsoleEntryAppearance.CommandOutput, false));
        private static readonly SolidColorBrush DebugBrush =
            new(ColorFor(ConsoleEntryAppearance.Debug, false));
        private static readonly SolidColorBrush InformationBrush =
            new(ColorFor(ConsoleEntryAppearance.Info, false));
        private static readonly SolidColorBrush WarningBrush =
            new(ColorFor(ConsoleEntryAppearance.Warning, false));
        private static readonly SolidColorBrush ErrorBrush =
            new(ColorFor(ConsoleEntryAppearance.Error, false));

        private static bool _isLight;
        private static bool _applied;

        public static void Apply(bool isLight)
        {
            if (_applied && _isLight == isLight) return;
            _applied = true;
            _isLight = isLight;
            CommandInputBrush.Color = ColorFor(ConsoleEntryAppearance.CommandInput, isLight);
            CommandOutputBrush.Color = ColorFor(ConsoleEntryAppearance.CommandOutput, isLight);
            DebugBrush.Color = ColorFor(ConsoleEntryAppearance.Debug, isLight);
            InformationBrush.Color = ColorFor(ConsoleEntryAppearance.Info, isLight);
            WarningBrush.Color = ColorFor(ConsoleEntryAppearance.Warning, isLight);
            ErrorBrush.Color = ColorFor(ConsoleEntryAppearance.Error, isLight);
        }

        public static SolidColorBrush Get(ConsoleEntryAppearance appearance) => appearance switch
        {
            ConsoleEntryAppearance.CommandInput => CommandInputBrush,
            ConsoleEntryAppearance.CommandOutput => CommandOutputBrush,
            ConsoleEntryAppearance.Debug => DebugBrush,
            ConsoleEntryAppearance.Warning => WarningBrush,
            ConsoleEntryAppearance.Error => ErrorBrush,
            _ => InformationBrush,
        };

        private static Color ColorFor(ConsoleEntryAppearance appearance, bool isLight) => (appearance, isLight) switch
        {
            // 暗色主题沿用原终端配色；浅色主题换成在白底上对比度足够高的深色。
            (ConsoleEntryAppearance.CommandInput, false) => Color.FromArgb(0xFF, 0x61, 0xAF, 0xEF),
            (ConsoleEntryAppearance.CommandOutput, false) => Color.FromArgb(0xFF, 0x4E, 0xC9, 0xB0),
            (ConsoleEntryAppearance.Debug, false) => Color.FromArgb(0xFF, 0x8C, 0x8C, 0x8C),
            (ConsoleEntryAppearance.Warning, false) => Color.FromArgb(0xFF, 0xE5, 0xC0, 0x7B),
            (ConsoleEntryAppearance.Error, false) => Color.FromArgb(0xFF, 0xE0, 0x6C, 0x75),
            (ConsoleEntryAppearance.Info, false) => Color.FromArgb(0xFF, 0xD4, 0xD4, 0xD4),

            (ConsoleEntryAppearance.CommandInput, true) => Color.FromArgb(0xFF, 0x00, 0x5F, 0xB8),
            (ConsoleEntryAppearance.CommandOutput, true) => Color.FromArgb(0xFF, 0x0F, 0x7B, 0x6C),
            (ConsoleEntryAppearance.Debug, true) => Color.FromArgb(0xFF, 0x57, 0x60, 0x6A),
            (ConsoleEntryAppearance.Warning, true) => Color.FromArgb(0xFF, 0x8A, 0x5A, 0x00),
            (ConsoleEntryAppearance.Error, true) => Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C),
            _ => Color.FromArgb(0xFF, 0x1F, 0x23, 0x28),
        };
    }
}
