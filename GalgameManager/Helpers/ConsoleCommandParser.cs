using System.Globalization;

namespace GalgameManager.Helpers;

/// <summary>控制台内置命令。</summary>
public enum ConsoleCommand
{
    /// <summary>未知命令。</summary>
    Unknown,

    /// <summary>help：列出全部命令与用法。</summary>
    Help,

    /// <summary>env：打印版本、部署模式、路径等环境信息。</summary>
    Env,

    /// <summary>game &lt;query&gt;：按名字/UUID 查游戏。</summary>
    Game,

    /// <summary>track：打印当前活跃的 RecordPlayTimeTask 快照。</summary>
    Track,

    /// <summary>config list [prefix]：列出安全只读配置白名单。</summary>
    ConfigList,

    /// <summary>config get &lt;key&gt;：读单个配置值。</summary>
    ConfigGet,

    /// <summary>tray rebuild：强制重建托盘菜单。</summary>
    TrayRebuild,

    /// <summary>notify summary：手动触发一次「本次游玩小结」气泡。</summary>
    NotifySummary,

    /// <summary>notify break：手动触发一次「休息提醒」气泡。</summary>
    NotifyBreak,

    /// <summary>gc：强制垃圾回收并打印内存占用。</summary>
    Gc,

    /// <summary>clear：清空控制台输出。</summary>
    Clear,

    /// <summary>cache stats：统计外部缓存。</summary>
    CacheStats,

    /// <summary>cache clear：清理外部缓存。</summary>
    CacheClear,

    /// <summary>task list：列出全部后台任务。</summary>
    TaskList,

    /// <summary>plugin list：列出已安装插件。</summary>
    PluginList,

    /// <summary>staff &lt;query&gt;：按姓名/别名/外部 ID 查制作人员。</summary>
    Staff,

    /// <summary>errors [n]：显示最近 n 条警告/错误日志。</summary>
    Errors,
}

/// <summary>
/// 命令解析结果。<br/>
/// 错误与用法只返回本地化资源 key（与参数），不在这里调用 WinUI 资源 API——
/// 解析器必须保持零 WinRT，才能在无 bootstrap 的单测进程里运行；
/// 真正的 <c>GetLocalized()</c> 渲染由 <c>ConsoleViewModel</c> 负责。
/// </summary>
/// <param name="Command">解析出的命令；无法识别时为 <see cref="ConsoleCommand.Unknown"/></param>
/// <param name="Args">去引号后的参数列表（<c>errors</c> 会返回夹逼后的条数）</param>
/// <param name="ErrorKey">错误文案的资源 key；成功时为 <c>null</c></param>
/// <param name="ErrorArgs">错误文案的格式化参数；无参数时为空集合</param>
/// <param name="UsageKey">该命令用法提示的资源 key；未知命令时为 null</param>
public sealed record ConsoleCommandParseResult(
    ConsoleCommand Command,
    IReadOnlyList<string> Args,
    string? ErrorKey,
    IReadOnlyList<string> ErrorArgs,
    string? UsageKey);

/// <summary>
/// 控制台命令的分词与白名单分派。纯 C#、零反射、零 WinRT。<br/>
/// 分词支持双引号包裹的参数（引号内的空格不分割，引号本身被剥掉），
/// 与常见 shell 的行为一致；不处理转义与单引号，控制台命令用不到。<br/>
/// <b>任何输入都不抛异常</b>——缺参、未知命令、空输入都返回结构化错误，
/// 由调用方回显到控制台。
/// </summary>
public static class ConsoleCommandParser
{
    /// <summary>
    /// 解析一行输入。<br/>
    /// 空行 / 纯空白返回 <see cref="ConsoleCommand.Unknown"/> 且 <see cref="ConsoleCommandParseResult.ErrorKey"/> 为 <c>null</c>
    /// （调用方应直接忽略，不要回显错误）。
    /// </summary>
    public static ConsoleCommandParseResult Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return Unknown();

        List<string> tokens = Tokenize(input);
        if (tokens.Count == 0) return Unknown();

        string head = tokens[0];
        List<string> args = tokens.GetRange(1, tokens.Count - 1);

        switch (head.ToLowerInvariant())
        {
            case "help":
            case "?":
                return Ok(ConsoleCommand.Help, args, UsageOf(ConsoleCommand.Help));

            case "env":
                return Ok(ConsoleCommand.Env, args, UsageOf(ConsoleCommand.Env));

            case "game":
                return args.Count == 0
                    ? Fail(ConsoleCommand.Game, args, "ConsolePage_Parse_Game_MissingArg",
                        UsageOf(ConsoleCommand.Game))
                    : Ok(ConsoleCommand.Game, args, UsageOf(ConsoleCommand.Game));

            case "track":
                return Ok(ConsoleCommand.Track, args, UsageOf(ConsoleCommand.Track));

            case "config":
                return ParseConfig(args);

            case "tray":
                return ParseTray(args);

            case "notify":
                return ParseNotify(args);

            case "gc":
                return Ok(ConsoleCommand.Gc, args, UsageOf(ConsoleCommand.Gc));

            case "clear":
            case "cls":
                return Ok(ConsoleCommand.Clear, args, UsageOf(ConsoleCommand.Clear));

            case "cache":
                return ParseCache(args);

            case "task":
                return ParseTask(args);

            case "plugin":
                return ParsePlugin(args);

            case "staff":
                return args.Count == 0
                    ? Fail(ConsoleCommand.Staff, args, "ConsolePage_Parse_Staff_MissingArg",
                        UsageOf(ConsoleCommand.Staff))
                    : Ok(ConsoleCommand.Staff, args, UsageOf(ConsoleCommand.Staff));

            case "errors":
                return ParseErrors(args);

            default:
                return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_UnknownCommand",
                    UsageOf(ConsoleCommand.Help), head);
        }
    }

    private static ConsoleCommandParseResult ParseConfig(List<string> args)
    {
        if (args.Count == 0)
            return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Config_MissingSubcommand",
                UsageOf(ConsoleCommand.ConfigList) + "\n" + UsageOf(ConsoleCommand.ConfigGet));

        string sub = args[0];
        List<string> rest = args.GetRange(1, args.Count - 1);

        if (sub.Equals("list", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.ConfigList, rest, UsageOf(ConsoleCommand.ConfigList));

        if (sub.Equals("get", StringComparison.OrdinalIgnoreCase))
        {
            if (rest.Count == 0)
                return Fail(ConsoleCommand.ConfigGet, rest, "ConsolePage_Parse_Config_Get_MissingKey",
                    UsageOf(ConsoleCommand.ConfigGet));
            if (rest.Count > 1)
                return Fail(ConsoleCommand.ConfigGet, rest, "ConsolePage_Parse_Config_Get_TooManyArgs",
                    UsageOf(ConsoleCommand.ConfigGet));
            return Ok(ConsoleCommand.ConfigGet, rest, UsageOf(ConsoleCommand.ConfigGet));
        }

        return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Config_UnknownSubcommand",
            UsageOf(ConsoleCommand.ConfigList) + "\n" + UsageOf(ConsoleCommand.ConfigGet), sub);
    }

    private static ConsoleCommandParseResult ParseTray(List<string> args)
    {
        if (args.Count == 1 && args[0].Equals("rebuild", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.TrayRebuild, args, UsageOf(ConsoleCommand.TrayRebuild));

        return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Tray_UnknownSubcommand",
            UsageOf(ConsoleCommand.TrayRebuild), string.Join(' ', args));
    }

    private static ConsoleCommandParseResult ParseNotify(List<string> args)
    {
        if (args.Count != 1)
            return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Notify_MissingSubcommand",
                UsageOf(ConsoleCommand.NotifySummary) + "\n" + UsageOf(ConsoleCommand.NotifyBreak));

        if (args[0].Equals("summary", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.NotifySummary, args, UsageOf(ConsoleCommand.NotifySummary));
        if (args[0].Equals("break", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.NotifyBreak, args, UsageOf(ConsoleCommand.NotifyBreak));

        return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Notify_UnknownSubcommand",
            UsageOf(ConsoleCommand.NotifySummary) + "\n" + UsageOf(ConsoleCommand.NotifyBreak), args[0]);
    }

    private static ConsoleCommandParseResult ParseCache(List<string> args)
    {
        string? usage = UsageOf(ConsoleCommand.CacheStats) + "\n" + UsageOf(ConsoleCommand.CacheClear);
        if (args.Count == 0)
            return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Cache_MissingSubcommand", usage);

        if (args.Count == 1 && args[0].Equals("stats", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.CacheStats, args, UsageOf(ConsoleCommand.CacheStats));
        if (args.Count == 1 && args[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.CacheClear, args, UsageOf(ConsoleCommand.CacheClear));

        return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Cache_UnknownSubcommand", usage,
            string.Join(' ', args));
    }

    private static ConsoleCommandParseResult ParseTask(List<string> args)
    {
        string? usage = UsageOf(ConsoleCommand.TaskList);
        if (args.Count == 0)
            return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Task_MissingSubcommand", usage);
        if (args.Count == 1 && args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.TaskList, args, usage);
        return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Task_UnknownSubcommand", usage,
            string.Join(' ', args));
    }

    private static ConsoleCommandParseResult ParsePlugin(List<string> args)
    {
        string? usage = UsageOf(ConsoleCommand.PluginList);
        if (args.Count == 0)
            return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Plugin_MissingSubcommand", usage);
        if (args.Count == 1 && args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.PluginList, args, usage);
        return Fail(ConsoleCommand.Unknown, args, "ConsolePage_Parse_Plugin_UnknownSubcommand", usage,
            string.Join(' ', args));
    }

    private static ConsoleCommandParseResult ParseErrors(List<string> args)
    {
        string? usage = UsageOf(ConsoleCommand.Errors);
        if (args.Count == 0)
            return Ok(ConsoleCommand.Errors, ["10"], usage);
        if (args.Count > 1)
            return Fail(ConsoleCommand.Errors, args, "ConsolePage_Parse_Errors_TooManyArgs", usage);
        if (!int.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
            return Fail(ConsoleCommand.Errors, args, "ConsolePage_Parse_Errors_InvalidCount", usage, args[0]);

        count = Math.Clamp(count, 1, 50);
        return Ok(ConsoleCommand.Errors, [count.ToString(CultureInfo.InvariantCulture)], usage);
    }

    /// <summary>
    /// 分词：按空白切分，双引号内的内容视为一个 token 且引号被剥掉。<br/>
    /// 示例：<c>game "My Game (2024)"</c> → <c>["game", "My Game (2024)"]</c>。
    /// </summary>
    public static List<string> Tokenize(string input)
    {
        List<string> tokens = [];
        System.Text.StringBuilder current = new();
        var inQuotes = false;
        var hasContent = false;

        foreach (char c in input)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasContent = true; // 空引号 "" 也视为一个（空）token
                continue;
            }
            if (!inQuotes && char.IsWhiteSpace(c))
            {
                if (hasContent) tokens.Add(current.ToString());
                current.Clear();
                hasContent = false;
                continue;
            }
            current.Append(c);
            hasContent = true;
        }
        if (hasContent) tokens.Add(current.ToString());
        return tokens;
    }

    /// <summary>某条命令的用法提示资源 key；未知命令返回 <c>null</c>。</summary>
    public static string? UsageOf(ConsoleCommand command) => command switch
    {
        ConsoleCommand.Help => "ConsolePage_Usage_Help",
        ConsoleCommand.Env => "ConsolePage_Usage_Env",
        ConsoleCommand.Game => "ConsolePage_Usage_Game",
        ConsoleCommand.Track => "ConsolePage_Usage_Track",
        ConsoleCommand.ConfigList => "ConsolePage_Usage_ConfigList",
        ConsoleCommand.ConfigGet => "ConsolePage_Usage_ConfigGet",
        ConsoleCommand.TrayRebuild => "ConsolePage_Usage_TrayRebuild",
        ConsoleCommand.NotifySummary => "ConsolePage_Usage_NotifySummary",
        ConsoleCommand.NotifyBreak => "ConsolePage_Usage_NotifyBreak",
        ConsoleCommand.Gc => "ConsolePage_Usage_Gc",
        ConsoleCommand.Clear => "ConsolePage_Usage_Clear",
        ConsoleCommand.CacheStats => "ConsolePage_Usage_CacheStats",
        ConsoleCommand.CacheClear => "ConsolePage_Usage_CacheClear",
        ConsoleCommand.TaskList => "ConsolePage_Usage_TaskList",
        ConsoleCommand.PluginList => "ConsolePage_Usage_PluginList",
        ConsoleCommand.Staff => "ConsolePage_Usage_Staff",
        ConsoleCommand.Errors => "ConsolePage_Usage_Errors",
        _ => null,
    };

    private static ConsoleCommandParseResult Ok(ConsoleCommand command, List<string> args, string? usageKey)
        => new(command, args, null, [], usageKey);

    private static ConsoleCommandParseResult Fail(ConsoleCommand command, List<string> args, string errorKey,
        string? usageKey, params string[] errorArgs)
        => new(command, args, errorKey, errorArgs, usageKey);

    private static ConsoleCommandParseResult Unknown()
        => new(ConsoleCommand.Unknown, [], null, [], null);
}
