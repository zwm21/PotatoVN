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
}

/// <summary>命令解析结果。</summary>
/// <param name="Command">解析出的命令；无法识别时为 <see cref="ConsoleCommand.Unknown"/></param>
/// <param name="Args">去引号后的参数列表</param>
/// <param name="Error">人类可读的错误信息；成功时为 <c>null</c></param>
/// <param name="Usage">该命令的用法提示；未知命令时为 null</param>
public sealed record ConsoleCommandParseResult(
    ConsoleCommand Command,
    IReadOnlyList<string> Args,
    string? Error,
    string? Usage);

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
    /// 空行 / 纯空白返回 <see cref="ConsoleCommand.Unknown"/> 且 <see cref="ConsoleCommandParseResult.Error"/> 为 <c>null</c>
    /// （调用方应直接忽略，不要回显错误）。
    /// </summary>
    public static ConsoleCommandParseResult Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return Unknown(null, null);

        List<string> tokens = Tokenize(input);
        if (tokens.Count == 0) return Unknown(null, null);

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
                    ? Fail(ConsoleCommand.Game, args, "缺少参数：游戏名或 UUID",
                        UsageOf(ConsoleCommand.Game))
                    : Ok(ConsoleCommand.Game, args, UsageOf(ConsoleCommand.Game));

            case "track":
                return Ok(ConsoleCommand.Track, args, UsageOf(ConsoleCommand.Track));

            case "config":
                return ParseConfig(args);

            case "tray":
                return args.Count == 1 && args[0].Equals("rebuild", StringComparison.OrdinalIgnoreCase)
                    ? Ok(ConsoleCommand.TrayRebuild, args, UsageOf(ConsoleCommand.TrayRebuild))
                    : Fail(ConsoleCommand.Unknown, args,
                        "未知子命令：tray " + string.Join(' ', args), UsageOf(ConsoleCommand.TrayRebuild));

            case "notify":
                return ParseNotify(args);

            case "gc":
                return Ok(ConsoleCommand.Gc, args, UsageOf(ConsoleCommand.Gc));

            case "clear":
            case "cls":
                return Ok(ConsoleCommand.Clear, args, UsageOf(ConsoleCommand.Clear));

            default:
                return Fail(ConsoleCommand.Unknown, args, $"未知命令：{head}", UsageOf(ConsoleCommand.Help));
        }
    }

    private static ConsoleCommandParseResult ParseConfig(List<string> args)
    {
        if (args.Count == 0)
            return Fail(ConsoleCommand.Unknown, args, "config 需要子命令：list 或 get",
                UsageOf(ConsoleCommand.ConfigList) + "\n" + UsageOf(ConsoleCommand.ConfigGet));

        string sub = args[0];
        List<string> rest = args.GetRange(1, args.Count - 1);

        if (sub.Equals("list", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.ConfigList, rest, UsageOf(ConsoleCommand.ConfigList));

        if (sub.Equals("get", StringComparison.OrdinalIgnoreCase))
        {
            if (rest.Count == 0)
                return Fail(ConsoleCommand.ConfigGet, rest, "缺少参数：配置键名",
                    UsageOf(ConsoleCommand.ConfigGet));
            if (rest.Count > 1)
                return Fail(ConsoleCommand.ConfigGet, rest, "参数过多：config get 只接受一个键名",
                    UsageOf(ConsoleCommand.ConfigGet));
            return Ok(ConsoleCommand.ConfigGet, rest, UsageOf(ConsoleCommand.ConfigGet));
        }

        return Fail(ConsoleCommand.Unknown, args, $"未知子命令：config {sub}",
            UsageOf(ConsoleCommand.ConfigList) + "\n" + UsageOf(ConsoleCommand.ConfigGet));
    }

    private static ConsoleCommandParseResult ParseNotify(List<string> args)
    {
        if (args.Count != 1)
            return Fail(ConsoleCommand.Unknown, args, "notify 需要一个子命令：summary 或 break",
                UsageOf(ConsoleCommand.NotifySummary) + "\n" + UsageOf(ConsoleCommand.NotifyBreak));

        if (args[0].Equals("summary", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.NotifySummary, args, UsageOf(ConsoleCommand.NotifySummary));
        if (args[0].Equals("break", StringComparison.OrdinalIgnoreCase))
            return Ok(ConsoleCommand.NotifyBreak, args, UsageOf(ConsoleCommand.NotifyBreak));

        return Fail(ConsoleCommand.Unknown, args, $"未知子命令：notify {args[0]}",
            UsageOf(ConsoleCommand.NotifySummary) + "\n" + UsageOf(ConsoleCommand.NotifyBreak));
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

    /// <summary>某条命令的用法提示。</summary>
    public static string? UsageOf(ConsoleCommand command) => command switch
    {
        ConsoleCommand.Help => "help - 显示全部命令与用法",
        ConsoleCommand.Env => "env - 打印版本、部署模式、日志与数据库路径",
        ConsoleCommand.Game => "game <name|uuid> - 查询游戏（名字支持模糊匹配）",
        ConsoleCommand.Track => "track - 打印当前正在追踪的游玩任务快照",
        ConsoleCommand.ConfigList => "config list [prefix] - 列出可查询的配置键（可按前缀过滤）",
        ConsoleCommand.ConfigGet => "config get <key> - 读取单个配置值（仅白名单内的安全键）",
        ConsoleCommand.TrayRebuild => "tray rebuild - 强制重建托盘右键菜单",
        ConsoleCommand.NotifySummary => "notify summary - 手动触发一次「本次游玩小结」气泡",
        ConsoleCommand.NotifyBreak => "notify break - 手动触发一次「休息提醒」气泡",
        ConsoleCommand.Gc => "gc - 强制垃圾回收并打印内存占用",
        ConsoleCommand.Clear => "clear - 清空控制台输出",
        _ => null,
    };

    private static ConsoleCommandParseResult Ok(ConsoleCommand command, List<string> args, string? usage)
        => new(command, args, null, usage);

    private static ConsoleCommandParseResult Fail(ConsoleCommand command, List<string> args, string error,
        string? usage)
        => new(command, args, error, usage);

    private static ConsoleCommandParseResult Unknown(string? error, string? usage)
        => new(ConsoleCommand.Unknown, [], error, usage);
}
