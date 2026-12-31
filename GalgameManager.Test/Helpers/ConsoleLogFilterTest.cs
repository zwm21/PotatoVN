using GalgameManager.Helpers;
using Serilog.Events;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleLogFilter"/> 测试。<br/>
/// 最重要的性质是<b>命令回显豁免日志级别筛选</b>——即使用户把级别切到 Fatal，
/// 命令输入/输出/错误也必须可见，否则命令打完看不到结果。
/// </summary>
[TestFixture]
public class ConsoleLogFilterTest
{
    private static ConsoleLogEntry Log(long sequence, LogEventLevel level, string message,
        string? exception = null)
        => new(sequence, DateTime.Now, level, ConsoleEntryKind.Log, message, exception);

    private static ConsoleLogEntry Cmd(long sequence, ConsoleEntryKind kind, string message)
        => new(sequence, DateTime.Now, LogEventLevel.Information, kind, message, null);

    private static readonly LogEventLevel? AnyLevel = null;

    #region 命令回显豁免级别筛选

    [Test]
    public void CommandEntries_BypassLevelFilter()
    {
        ConsoleLogEntry[] entries =
        [
            Cmd(1, ConsoleEntryKind.CommandInput, "config get memoryImprove"),
            Cmd(2, ConsoleEntryKind.CommandOutput, "true"),
            Cmd(3, ConsoleEntryKind.CommandError, "unknown key"),
        ];

        // 级别切到最高的 Fatal，命令回显仍必须全部可见
        List<ConsoleLogEntry> result =
            ConsoleLogFilter.Filter(entries, LogEventLevel.Fatal, null);

        Assert.That(result.Count, Is.EqualTo(3));
    }

    [Test]
    public void CommandEntries_BypassLevelFilter_EvenMixedWithLogs()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Verbose, "verbose log"),
            Cmd(2, ConsoleEntryKind.CommandInput, "track"),
            Log(3, LogEventLevel.Error, "error log"),
            Cmd(4, ConsoleEntryKind.CommandOutput, "tracking"),
        ];

        List<ConsoleLogEntry> result = ConsoleLogFilter.Filter(entries, LogEventLevel.Error, null);

        Assert.That(result.ConvertAll(e => e.Sequence), Is.EqualTo(new long[] { 2, 3, 4 }));
    }

    #endregion

    #region 级别边界

    [Test]
    public void LogEntries_BelowMinLevel_AreFilteredOut()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Verbose, "v"),
            Log(2, LogEventLevel.Debug, "d"),
            Log(3, LogEventLevel.Information, "i"),
            Log(4, LogEventLevel.Warning, "w"),
            Log(5, LogEventLevel.Error, "e"),
            Log(6, LogEventLevel.Fatal, "f"),
        ];

        List<ConsoleLogEntry> result = ConsoleLogFilter.Filter(entries, LogEventLevel.Warning, null);

        Assert.That(result.ConvertAll(e => e.Message), Is.EqualTo(new[] { "w", "e", "f" }));
    }

    [Test]
    public void LogEntries_AtMinLevel_AreKept()
    {
        ConsoleLogEntry[] entries = [Log(1, LogEventLevel.Warning, "w")];

        Assert.That(ConsoleLogFilter.Filter(entries, LogEventLevel.Warning, null).Count, Is.EqualTo(1));
    }

    [Test]
    public void NullMinLevel_KeepsAllLogEntries()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Verbose, "v"),
            Log(2, LogEventLevel.Debug, "d"),
            Log(3, LogEventLevel.Fatal, "f"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, null).Count, Is.EqualTo(3));
    }

    #endregion

    #region 关键词

    [Test]
    public void Keyword_MatchesMessageCaseInsensitively()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Information, "PotatoVN Started"),
            Log(2, LogEventLevel.Information, "potatovn ready"),
            Log(3, LogEventLevel.Information, "something else"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "POTATOVN").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1, 2 }));
    }

    [Test]
    public void Keyword_MatchesExceptionText()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Error, "load failed", "System.IO.FileNotFoundException: pvn_data.db"),
            Log(2, LogEventLevel.Error, "load failed", "System.NullReferenceException"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "FILENOTFOUND").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1 }));
    }

    [Test]
    public void Keyword_NullEmptyOrWhitespace_MeansNoFilter()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Information, "alpha"),
            Log(2, LogEventLevel.Information, "beta"),
        ];

        Assert.Multiple(() =>
        {
            Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, null).Count, Is.EqualTo(2));
            Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, string.Empty).Count, Is.EqualTo(2));
            Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "   ").Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void Keyword_SurroundingWhitespaceIsTrimmed()
    {
        ConsoleLogEntry[] entries = [Log(1, LogEventLevel.Information, "hello world")];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "  world  ").Count, Is.EqualTo(1));
    }

    [Test]
    public void Keyword_AlsoAppliesToCommandEntries()
    {
        ConsoleLogEntry[] entries =
        [
            Cmd(1, ConsoleEntryKind.CommandInput, "config list"),
            Cmd(2, ConsoleEntryKind.CommandOutput, "track"),
        ];

        // 命令回显只豁免级别筛选，不免疫关键词
        Assert.That(ConsoleLogFilter.Filter(entries, LogEventLevel.Fatal, "config").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1 }));
    }

    [Test]
    public void LevelAndKeyword_CombineAsAnd()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Verbose, "needle"),
            Log(2, LogEventLevel.Error, "needle"),
            Log(3, LogEventLevel.Error, "hay"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, LogEventLevel.Error, "needle").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 2 }));
    }

    #endregion

    [Test]
    public void Matches_NullSource_ReturnsEmpty()
    {
        Assert.That(ConsoleLogFilter.Filter(null!, AnyLevel, null), Is.Empty);
    }

    [Test]
    public void Filter_PreservesOriginalOrder()
    {
        ConsoleLogEntry[] entries =
        [
            Log(5, LogEventLevel.Error, "e5"),
            Log(1, LogEventLevel.Error, "e1"),
            Log(9, LogEventLevel.Error, "e9"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, LogEventLevel.Error, null).ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 5, 1, 9 }));
    }

    #region 高级过滤语法

    [Test]
    public void MultiTerm_RequiresAllTermsAsAnd()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Information, "alpha beta gamma"),
            Log(2, LogEventLevel.Information, "alpha only"),
            Log(3, LogEventLevel.Information, "beta only"),
            Log(4, LogEventLevel.Error, "alpha", "beta in exception"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "alpha beta").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1, 4 }));
    }

    [Test]
    public void QuotedPhrase_MatchesExactPhraseWithSpace()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Error, "SSL connection failed"),
            Log(2, LogEventLevel.Error, "SSL handshake failed; connection reset"),
            Log(3, LogEventLevel.Error, "ssl CONNECTION ok"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "\"SSL connection\"").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1, 3 }));
    }

    [Test]
    public void ExclusionTerm_AndExclusionPhrase_FilterOutMatches()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Error, "request timeout"),
            Log(2, LogEventLevel.Error, "request ok"),
            Log(3, LogEventLevel.Error, "bad thing happened"),
            Log(4, LogEventLevel.Error, "good thing happened"),
        ];

        Assert.Multiple(() =>
        {
            Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "request -timeout").ConvertAll(e => e.Sequence),
                Is.EqualTo(new long[] { 2 }));
            Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "thing -\"bad thing\"")
                    .ConvertAll(e => e.Sequence),
                Is.EqualTo(new long[] { 4 }));
        });
    }

    [Test]
    public void Exclusion_MatchesExceptionTextToo()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Error, "load", "System.TimeoutException: slow"),
            Log(2, LogEventLevel.Error, "load", "System.NullReferenceException"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "load -timeout").ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 2 }));
    }

    [Test]
    public void CombinedSyntax_SupportsPhraseAndExclusionAndAnd()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Error, "SSL connection failed after retry"),
            Log(2, LogEventLevel.Error, "SSL connection failed; timeout"),
            Log(3, LogEventLevel.Error, "SSL connection failed"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "\"SSL connection\" -timeout")
                .ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1, 3 }));
    }

    [Test]
    public void RegexMode_MatchesMessageAndExceptionCaseInsensitively()
    {
        ConsoleLogEntry[] entries =
        [
            Log(1, LogEventLevel.Error, "ERR-123 happened"),
            Log(2, LogEventLevel.Error, "load failed", "System.ERR-456: boom"),
            Log(3, LogEventLevel.Information, "nothing"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, @"err-\d+", useRegex: true)
                .ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1, 2 }));
    }

    [Test]
    public void RegexMode_AppliesToCommandEntriesToo()
    {
        ConsoleLogEntry[] entries =
        [
            Cmd(1, ConsoleEntryKind.CommandInput, "config get memoryImprove"),
            Cmd(2, ConsoleEntryKind.CommandOutput, "true"),
        ];

        Assert.That(ConsoleLogFilter.Filter(entries, LogEventLevel.Fatal, @"^config", useRegex: true)
                .ConvertAll(e => e.Sequence),
            Is.EqualTo(new long[] { 1 }));
    }

    [Test]
    public void InvalidRegex_DoesNotThrow_ReturnsInvalidQueryAndNoMatches()
    {
        ConsoleLogEntry[] entries = [Log(1, LogEventLevel.Error, "anything")];
        ConsoleLogQuery query = ConsoleLogQuery.Create("[", useRegex: true);

        Assert.Multiple(() =>
        {
            Assert.That(query.IsValid, Is.False);
            Assert.That(query.Error, Is.Not.Null.And.Not.Empty);
            Assert.That(query.Matches(entries[0]), Is.False);
            Assert.That(ConsoleLogFilter.Filter(entries, AnyLevel, "[", useRegex: true), Is.Empty);
            Assert.DoesNotThrow(() => ConsoleLogFilter.Matches(entries[0], AnyLevel, "(", useRegex: true));
        });
    }

    [Test]
    public void RegexTimeout_ReturnsNoMatchWithoutThrowing()
    {
        ConsoleLogEntry entry = Log(1, LogEventLevel.Error, new string('a', 5000) + "!");
        ConsoleLogQuery query = ConsoleLogQuery.Create("(a+)+$", useRegex: true);

        Assert.DoesNotThrow(() => Assert.That(query.Matches(entry), Is.False));
    }

    #endregion
}
