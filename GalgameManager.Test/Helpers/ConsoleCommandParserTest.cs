using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleCommandParser"/> 测试。<br/>
/// 覆盖全部 11 条命令、双引号参数分词、缺参报错、未知命令提示，
/// 以及「任何输入都不抛异常」这条硬约束。
/// </summary>
[TestFixture]
public class ConsoleCommandParserTest
{
    private static ConsoleCommandParseResult Parse(string input) => ConsoleCommandParser.Parse(input);

    #region 11 条命令

    [TestCase("help", ConsoleCommand.Help)]
    [TestCase("?", ConsoleCommand.Help)]
    [TestCase("env", ConsoleCommand.Env)]
    [TestCase("game 千恋万花", ConsoleCommand.Game)]
    [TestCase("track", ConsoleCommand.Track)]
    [TestCase("config list", ConsoleCommand.ConfigList)]
    [TestCase("config get memoryImprove", ConsoleCommand.ConfigGet)]
    [TestCase("tray rebuild", ConsoleCommand.TrayRebuild)]
    [TestCase("notify summary", ConsoleCommand.NotifySummary)]
    [TestCase("notify break", ConsoleCommand.NotifyBreak)]
    [TestCase("gc", ConsoleCommand.Gc)]
    [TestCase("clear", ConsoleCommand.Clear)]
    [TestCase("cls", ConsoleCommand.Clear)]
    public void Parse_AllBuiltInCommands_AreRecognized(string input, ConsoleCommand expected)
    {
        Assert.That(Parse(input).Command, Is.EqualTo(expected));
    }

    [Test]
    public void Parse_Commands_AreCaseInsensitive()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Parse("HELP").Command, Is.EqualTo(ConsoleCommand.Help));
            Assert.That(Parse("Env").Command, Is.EqualTo(ConsoleCommand.Env));
            Assert.That(Parse("GC").Command, Is.EqualTo(ConsoleCommand.Gc));
            Assert.That(Parse("Config List").Command, Is.EqualTo(ConsoleCommand.ConfigList));
        });
    }

    [Test]
    public void Parse_ValidCommands_HaveNoError()
    {
        string[] inputs =
        [
            "help", "env", "game foo", "track", "config list", "config get memoryImprove",
            "tray rebuild", "notify summary", "notify break", "gc", "clear",
        ];
        foreach (string input in inputs)
            Assert.That(Parse(input).Error, Is.Null, $"{input} 不应报错");
    }

    [Test]
    public void Parse_ProvidesUsageHintForEveryCommand()
    {
        ConsoleCommand[] commands =
        [
            ConsoleCommand.Help, ConsoleCommand.Env, ConsoleCommand.Game, ConsoleCommand.Track,
            ConsoleCommand.ConfigList, ConsoleCommand.ConfigGet, ConsoleCommand.TrayRebuild,
            ConsoleCommand.NotifySummary, ConsoleCommand.NotifyBreak, ConsoleCommand.Gc,
            ConsoleCommand.Clear,
        ];
        foreach (ConsoleCommand command in commands)
            Assert.That(ConsoleCommandParser.UsageOf(command), Is.Not.Null.And.Not.Empty,
                $"{command} 缺少用法提示");
    }

    #endregion

    #region 双引号分词

    [Test]
    public void Tokenize_QuotedArgument_KeepsSpacesAndStripsQuotes()
    {
        Assert.That(ConsoleCommandParser.Tokenize("game \"My Game (2024)\""),
            Is.EqualTo(new[] { "game", "My Game (2024)" }));
    }

    [Test]
    public void Tokenize_MultipleQuotedArguments()
    {
        Assert.That(ConsoleCommandParser.Tokenize("game \"a b\" \"c d\""),
            Is.EqualTo(new[] { "game", "a b", "c d" }));
    }

    [Test]
    public void Tokenize_ExtraWhitespace_IsCollapsed()
    {
        Assert.That(ConsoleCommandParser.Tokenize("  game    foo  "),
            Is.EqualTo(new[] { "game", "foo" }));
    }

    [Test]
    public void Tokenize_EmptyQuotes_ProducesEmptyToken()
    {
        Assert.That(ConsoleCommandParser.Tokenize("game \"\""), Is.EqualTo(new[] { "game", "" }));
    }

    [Test]
    public void Parse_QuotedGameName_PassesThroughAsSingleArg()
    {
        ConsoleCommandParseResult result = Parse("game \"千恋 万花\"");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Game));
            Assert.That(result.Args, Is.EqualTo(new[] { "千恋 万花" }));
        });
    }

    #endregion

    #region 缺参 / 参数过多

    [Test]
    public void Parse_GameWithoutArgument_ReportsMissingArgument()
    {
        ConsoleCommandParseResult result = Parse("game");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Game));
            Assert.That(result.Error, Does.Contain("缺少参数"));
            Assert.That(result.Usage, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public void Parse_ConfigGetWithoutArgument_ReportsMissingArgument()
    {
        ConsoleCommandParseResult result = Parse("config get");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.ConfigGet));
            Assert.That(result.Error, Does.Contain("缺少参数"));
        });
    }

    [Test]
    public void Parse_ConfigGetWithTooManyArguments_ReportsError()
    {
        ConsoleCommandParseResult result = Parse("config get a b");

        Assert.That(result.Error, Does.Contain("参数过多"));
    }

    [Test]
    public void Parse_ConfigWithoutSubcommand_ReportsError()
    {
        ConsoleCommandParseResult result = Parse("config");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(result.Error, Does.Contain("子命令"));
        });
    }

    [Test]
    public void Parse_ConfigUnknownSubcommand_ReportsError()
    {
        Assert.That(Parse("config frobnicate").Error, Does.Contain("未知子命令"));
    }

    [Test]
    public void Parse_TrayWrongSubcommand_ReportsError()
    {
        Assert.That(Parse("tray frobnicate").Error, Does.Contain("未知子命令"));
    }

    [Test]
    public void Parse_NotifyMissingSubcommand_ReportsError()
    {
        Assert.That(Parse("notify").Error, Does.Contain("子命令"));
    }

    [Test]
    public void Parse_NotifyUnknownSubcommand_ReportsError()
    {
        Assert.That(Parse("notify frobnicate").Error, Does.Contain("未知子命令"));
    }

    #endregion

    #region 空输入与未知命令

    [Test]
    public void Parse_EmptyOrWhitespace_ReturnsUnknownWithoutError()
    {
        // 空行不该回显错误，调用方应直接忽略
        Assert.Multiple(() =>
        {
            Assert.That(Parse(string.Empty).Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(Parse(string.Empty).Error, Is.Null);
            Assert.That(Parse("   ").Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(Parse("   ").Error, Is.Null);
            Assert.That(Parse("\t").Error, Is.Null);
        });
    }

    [Test]
    public void Parse_UnknownCommand_ReportsErrorWithHelpUsage()
    {
        ConsoleCommandParseResult result = Parse("frobnicate");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(result.Error, Does.Contain("未知命令"));
            Assert.That(result.Usage, Does.Contain("help"), "未知命令应提示去看 help");
        });
    }

    [Test]
    public void Parse_NeverThrows()
    {
        string[] inputs =
        [
            "", " ", "\t", "\"", "\"\"", "\"unclosed", "config", "config get",
            "config get a b c", "tray", "notify", "game", "!!!", "help extra args",
            "clear now", "env --verbose", "\0", "日本語 コマンド",
        ];
        foreach (string input in inputs)
            Assert.DoesNotThrow(() => Parse(input), $"输入不应抛异常：{input}");
    }

    #endregion

    #region 参数透传

    [Test]
    public void Parse_ConfigListPrefix_IsPassedThrough()
    {
        ConsoleCommandParseResult result = Parse("config list notify");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.ConfigList));
            Assert.That(result.Args, Is.EqualTo(new[] { "notify" }));
        });
    }

    [Test]
    public void Parse_ConfigGetKey_IsPassedThrough()
    {
        Assert.That(Parse("config get memoryImprove").Args, Is.EqualTo(new[] { "memoryImprove" }));
    }

    [Test]
    public void Parse_ExtraArgs_OnNoArgCommands_AreTolerated()
    {
        // help/clear/env/gc/track 不接受参数，但多给了也不该报错（控制台不是编译器）
        Assert.Multiple(() =>
        {
            Assert.That(Parse("help foo").Error, Is.Null);
            Assert.That(Parse("clear now").Error, Is.Null);
            Assert.That(Parse("gc foo").Error, Is.Null);
            Assert.That(Parse("track foo").Error, Is.Null);
        });
    }

    #endregion
}
