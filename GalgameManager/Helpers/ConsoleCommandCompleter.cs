namespace GalgameManager.Helpers;

/// <summary>
/// Mini CLI 的 Tab 自动补全助手。纯托管、零 WinRT、零反射：<br/>
/// · 一级命令名（含 <c>?</c> / <c>cls</c> 别名）；<br/>
/// · 各一级命令的子命令；<br/>
/// · <c>config get &lt;key&gt;</c> 与 <c>config list &lt;prefix&gt;</c> 的
///   <see cref="ConsoleConfigKeys"/> 白名单键（大小写不敏感前缀匹配）。
/// </summary>
public static class ConsoleCommandCompleter
{
    private static readonly string[] CommandNames =
    [
        "help", "?", "env", "game", "track", "config", "tray", "notify", "gc",
        "clear", "cls", "cache", "task", "plugin", "staff", "errors",
    ];

    private static readonly Dictionary<string, string[]> Subcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["config"] = ["list", "get"],
        ["notify"] = ["summary", "break"],
        ["tray"] = ["rebuild"],
        ["cache"] = ["stats", "clear"],
        ["task"] = ["list"],
        ["plugin"] = ["list"],
    };

    /// <summary>
    /// 返回当前输入末尾 token 的补全候选；无匹配时返回空集合。<br/>
    /// 只做前缀匹配，不修改输入；调用方用 <see cref="ApplyCandidate"/> 落地单一命中。
    /// </summary>
    public static IReadOnlyList<string> GetCandidates(string? input)
    {
        string text = input ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return CommandNames;

        bool trailingSpace = char.IsWhiteSpace(text[^1]);
        List<string> tokens = ConsoleCommandParser.Tokenize(text);
        if (tokens.Count == 0) return CommandNames;

        if (tokens.Count == 1 && !trailingSpace) return Filter(CommandNames, tokens[0]);
        if (tokens.Count == 1)
            return Subcommands.TryGetValue(tokens[0], out string[]? subs) ? Filter(subs, string.Empty) : [];

        if (tokens.Count == 2)
        {
            if (!trailingSpace)
                return Subcommands.TryGetValue(tokens[0], out string[]? subs) ? Filter(subs, tokens[1]) : [];
            return ArgumentCandidates(tokens[0], tokens[1], string.Empty);
        }

        if (tokens.Count == 3 && !trailingSpace)
            return ArgumentCandidates(tokens[0], tokens[1], tokens[2]);

        return [];
    }

    /// <summary>候选列表的最长公共前缀（大小写不敏感比较，返回首个候选的大小写形态）。</summary>
    public static string GetCommonPrefix(IReadOnlyList<string> candidates)
    {
        if (candidates.Count == 0) return string.Empty;
        string prefix = candidates[0];
        for (var i = 1; i < candidates.Count; i++)
        {
            string candidate = candidates[i];
            int max = Math.Min(prefix.Length, candidate.Length);
            var length = 0;
            while (length < max &&
                   char.ToLowerInvariant(prefix[length]) == char.ToLowerInvariant(candidate[length]))
                length++;
            prefix = prefix[..length];
            if (prefix.Length == 0) break;
        }
        return prefix;
    }

    /// <summary>把当前 token 替换为候选并补一个空格，方便继续输入后续参数。</summary>
    public static string ApplyCandidate(string? input, string candidate)
        => ReplaceCurrentToken(input, candidate, appendSpace: true);

    /// <summary>把当前 token 替换为指定文本；多候选公共前缀场景不追加空格。</summary>
    public static string ReplaceCurrentToken(string? input, string replacement, bool appendSpace)
    {
        string text = input ?? string.Empty;
        int tokenStart = FindCurrentTokenStart(text);
        string prefix = text[..tokenStart];
        return appendSpace ? prefix + replacement + " " : prefix + replacement;
    }

    private static int FindCurrentTokenStart(string text)
    {
        if (text.Length == 0) return 0;
        if (char.IsWhiteSpace(text[^1])) return text.Length;
        var index = text.Length;
        while (index > 0 && !char.IsWhiteSpace(text[index - 1])) index--;
        return index;
    }

    private static IReadOnlyList<string> ArgumentCandidates(string top, string sub, string prefix)
    {
        if (!top.Equals("config", StringComparison.OrdinalIgnoreCase)) return [];
        if (!sub.Equals("list", StringComparison.OrdinalIgnoreCase) &&
            !sub.Equals("get", StringComparison.OrdinalIgnoreCase)) return [];
        return Filter(ConsoleConfigKeys.All.Select(key => key.Key), prefix);
    }

    private static IReadOnlyList<string> Filter(IEnumerable<string> candidates, string prefix)
    {
        List<string> result = [];
        foreach (string candidate in candidates)
            if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                result.Add(candidate);
        return result;
    }
}
