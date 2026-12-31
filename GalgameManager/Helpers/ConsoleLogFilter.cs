using System.Text;
using System.Text.RegularExpressions;
using Serilog.Events;

namespace GalgameManager.Helpers;

/// <summary>
/// 控制台日志流的筛选逻辑。纯静态函数、零 WinRT / <c>App</c> 依赖。<br/>
/// <b>硬规则：命令回显豁免日志级别筛选</b>——即使用户把级别切到 <c>Fatal</c>，
/// 命令输入/输出/错误也必须可见，否则命令打完看不到结果，控制台等于残废。<br/>
/// 关键词支持空格分隔的多词 AND、双引号短语、<c>-词</c> / <c>-"短语"</c> 排除；
/// 也可切换为正则模式（带 100ms 超时防 ReDoS，非法正则不抛异常）。
/// </summary>
public static class ConsoleLogFilter
{
    /// <summary>判断单条记录是否匹配当前筛选条件。</summary>
    /// <param name="entry">待判断的记录</param>
    /// <param name="minLevel">最低日志级别；<c>null</c> 表示不限级别</param>
    /// <param name="keyword">关键词/过滤表达式；<c>null</c> / 空 / 纯空白表示不限关键词</param>
    /// <param name="useRegex">是否把 <paramref name="keyword"/> 当正则表达式</param>
    public static bool Matches(ConsoleLogEntry entry, LogEventLevel? minLevel, string? keyword,
        bool useRegex = false)
        => MatchesQuery(entry, minLevel, ConsoleLogQuery.Create(keyword, useRegex));

    /// <summary>用已编译的查询判断单条记录；供一次筛选大量条目时复用。</summary>
    public static bool MatchesQuery(ConsoleLogEntry entry, LogEventLevel? minLevel, ConsoleLogQuery query)
    {
        if (entry.Kind != ConsoleEntryKind.Log) return query.Matches(entry);

        if (minLevel is { } level && entry.Level < level) return false;
        return query.Matches(entry);
    }

    /// <summary>
    /// 从源序列里筛出匹配项，保持原顺序。<br/>
    /// 入参出参都是普通 <see cref="IReadOnlyList{T}"/> / <see cref="List{T}"/>，
    /// 不涉及任何 WinRT 投影集合，因此可以安全使用 LINQ。
    /// </summary>
    public static List<ConsoleLogEntry> Filter(IReadOnlyList<ConsoleLogEntry> source,
        LogEventLevel? minLevel, string? keyword, bool useRegex = false)
        => FilterWithQuery(source, minLevel, ConsoleLogQuery.Create(keyword, useRegex));

    /// <summary>用已编译的查询筛选；非法正则等无效查询会安全返回空结果。</summary>
    public static List<ConsoleLogEntry> FilterWithQuery(IReadOnlyList<ConsoleLogEntry> source,
        LogEventLevel? minLevel, ConsoleLogQuery query)
    {
        List<ConsoleLogEntry> result = [];
        if (source is null) return result;
        for (var i = 0; i < source.Count; i++)
            if (MatchesQuery(source[i], minLevel, query))
                result.Add(source[i]);
        return result;
    }
}

/// <summary>
/// 已解析的关键词/正则查询。<br/>
/// 默认模式支持空格分隔的多词 AND、双引号短语、<c>-词</c> / <c>-"短语"</c> 排除；
/// 正则模式带 100ms <c>matchTimeout</c>，非法正则不抛异常，而是通过
/// <see cref="IsValid"/> / <see cref="Error"/> 暴露错误状态并让所有条目安全地不匹配。
/// </summary>
public sealed class ConsoleLogQuery
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly ConsoleLogQuery EmptyQuery = new(null, [], false, true, null);

    private readonly Regex? _regex;
    private readonly IReadOnlyList<FilterTerm> _terms;
    private readonly bool _isRegexMode;

    /// <summary>是否存在有效的过滤条件；空查询表示匹配全部。</summary>
    public bool IsActive { get; }

    /// <summary>查询语法是否有效（目前只有非法正则会让它变成 <c>false</c>）。</summary>
    public bool IsValid { get; }

    /// <summary>无效查询的错误详情；有效时为 <c>null</c>。</summary>
    public string? Error { get; }

    private ConsoleLogQuery(Regex? regex, IReadOnlyList<FilterTerm> terms, bool isRegexMode, bool isValid,
        string? error)
    {
        _regex = regex;
        _terms = terms;
        _isRegexMode = isRegexMode;
        IsValid = isValid;
        Error = error;
        IsActive = regex is not null || terms.Count > 0;
    }

    /// <summary>创建查询；任何输入都不抛异常。</summary>
    public static ConsoleLogQuery Create(string? keyword, bool useRegex = false)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return EmptyQuery;

        if (useRegex)
        {
            try
            {
                Regex regex = new(keyword, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
                return new ConsoleLogQuery(regex, [], true, true, null);
            }
            catch (ArgumentException e)
            {
                return new ConsoleLogQuery(null, [], true, false, e.Message);
            }
        }

        List<FilterTerm> terms = ParseTerms(keyword);
        if (terms.Count == 0) return EmptyQuery;
        return new ConsoleLogQuery(null, terms, false, true, null);
    }

    /// <summary>判断单条记录是否满足查询；非法正则或匹配超时返回 <c>false</c>。</summary>
    public bool Matches(ConsoleLogEntry entry)
    {
        if (!IsValid) return false;
        if (!IsActive) return true;

        if (_isRegexMode && _regex is not null)
        {
            try
            {
                if (!string.IsNullOrEmpty(entry.Message) && _regex.IsMatch(entry.Message)) return true;
                return !string.IsNullOrEmpty(entry.Exception) && _regex.IsMatch(entry.Exception);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        for (var i = 0; i < _terms.Count; i++)
        {
            FilterTerm term = _terms[i];
            bool hit = Contains(entry, term.Text);
            if (term.Negated ? hit : !hit) return false;
        }
        return true;
    }

    private static bool Contains(ConsoleLogEntry entry, string term) =>
        (entry.Message is not null && entry.Message.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
        (entry.Exception is not null && entry.Exception.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static List<FilterTerm> ParseTerms(string keyword)
    {
        List<FilterTerm> terms = [];
        StringBuilder current = new();
        var inQuotes = false;
        var negated = false;
        var tokenStarted = false;

        foreach (char c in keyword)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                tokenStarted = true;
                continue;
            }
            if (!inQuotes && char.IsWhiteSpace(c))
            {
                FlushTerm(terms, current, ref negated, ref tokenStarted);
                continue;
            }
            if (!inQuotes && c == '-' && !tokenStarted)
            {
                negated = true;
                tokenStarted = true;
                continue;
            }
            current.Append(c);
            tokenStarted = true;
        }
        FlushTerm(terms, current, ref negated, ref tokenStarted);
        return terms;
    }

    private static void FlushTerm(List<FilterTerm> terms, StringBuilder current, ref bool negated,
        ref bool tokenStarted)
    {
        if (current.Length > 0) terms.Add(new FilterTerm(negated, current.ToString()));
        current.Clear();
        negated = false;
        tokenStarted = false;
    }

    private readonly record struct FilterTerm(bool Negated, string Text);
}
