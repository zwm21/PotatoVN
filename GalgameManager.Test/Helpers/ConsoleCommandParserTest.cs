using System.Xml.Linq;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleCommandParser"/> 测试。<br/>
/// 覆盖全部内置命令、双引号参数分词、缺参/非法参数报错、未知命令提示，
/// 以及「任何输入都不抛异常」「错误/用法只返回本地化 key」这两条硬约束。
/// </summary>
[TestFixture]
public class ConsoleCommandParserTest
{
    private static ConsoleCommandParseResult Parse(string input) => ConsoleCommandParser.Parse(input);

    #region 内置命令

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
    [TestCase("cache stats", ConsoleCommand.CacheStats)]
    [TestCase("cache clear", ConsoleCommand.CacheClear)]
    [TestCase("task list", ConsoleCommand.TaskList)]
    [TestCase("plugin list", ConsoleCommand.PluginList)]
    [TestCase("staff foo", ConsoleCommand.Staff)]
    [TestCase("errors", ConsoleCommand.Errors)]
    [TestCase("errors 5", ConsoleCommand.Errors)]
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
            Assert.That(Parse("Cache Stats").Command, Is.EqualTo(ConsoleCommand.CacheStats));
            Assert.That(Parse("Task LIST").Command, Is.EqualTo(ConsoleCommand.TaskList));
            Assert.That(Parse("Plugin List").Command, Is.EqualTo(ConsoleCommand.PluginList));
            Assert.That(Parse("STAFF Foo").Command, Is.EqualTo(ConsoleCommand.Staff));
        });
    }

    [Test]
    public void Parse_ValidCommands_HaveNoError()
    {
        string[] inputs =
        [
            "help", "env", "game foo", "track", "config list", "config get memoryImprove",
            "tray rebuild", "notify summary", "notify break", "gc", "clear",
            "cache stats", "cache clear", "task list", "plugin list", "staff foo", "errors", "errors 5",
        ];
        foreach (string input in inputs)
            Assert.That(Parse(input).ErrorKey, Is.Null, $"{input} 不应报错");
    }

    [Test]
    public void Parse_ProvidesUsageHintForEveryCommand()
    {
        foreach (ConsoleCommand command in Enum.GetValues<ConsoleCommand>())
        {
            if (command == ConsoleCommand.Unknown) continue;
            Assert.That(ConsoleCommandParser.UsageOf(command), Is.Not.Null.And.Not.Empty,
                $"{command} 缺少用法提示");
        }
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
        Assert.That(ConsoleCommandParser.Tokenize("  game    foo  "), Is.EqualTo(new[] { "game", "foo" }));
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

    #region 缺参 / 参数过多 / 未知子命令

    [Test]
    public void Parse_GameWithoutArgument_ReportsMissingArgument()
    {
        ConsoleCommandParseResult result = Parse("game");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Game));
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Game_MissingArg"));
            Assert.That(result.UsageKey, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public void Parse_ConfigGetWithoutArgument_ReportsMissingArgument()
    {
        ConsoleCommandParseResult result = Parse("config get");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.ConfigGet));
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Config_Get_MissingKey"));
        });
    }

    [Test]
    public void Parse_ConfigGetWithTooManyArguments_ReportsError()
    {
        Assert.That(Parse("config get a b").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Config_Get_TooManyArgs"));
    }

    [Test]
    public void Parse_ConfigWithoutSubcommand_ReportsError()
    {
        ConsoleCommandParseResult result = Parse("config");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Config_MissingSubcommand"));
        });
    }

    [Test]
    public void Parse_ConfigUnknownSubcommand_ReportsError()
    {
        ConsoleCommandParseResult result = Parse("config frobnicate");

        Assert.Multiple(() =>
        {
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Config_UnknownSubcommand"));
            Assert.That(result.ErrorArgs, Is.EqualTo(new[] { "frobnicate" }));
        });
    }

    [Test]
    public void Parse_TrayWrongSubcommand_ReportsError()
    {
        Assert.That(Parse("tray frobnicate").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Tray_UnknownSubcommand"));
    }

    [Test]
    public void Parse_NotifyMissingSubcommand_ReportsError()
    {
        Assert.That(Parse("notify").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Notify_MissingSubcommand"));
    }

    [Test]
    public void Parse_NotifyUnknownSubcommand_ReportsError()
    {
        Assert.That(Parse("notify frobnicate").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Notify_UnknownSubcommand"));
    }

    [Test]
    public void Parse_CacheWithoutSubcommand_ReportsError()
    {
        Assert.That(Parse("cache").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Cache_MissingSubcommand"));
    }

    [Test]
    public void Parse_CacheUnknownSubcommand_ReportsError()
    {
        ConsoleCommandParseResult result = Parse("cache frobnicate");

        Assert.Multiple(() =>
        {
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Cache_UnknownSubcommand"));
            Assert.That(result.ErrorArgs, Is.EqualTo(new[] { "frobnicate" }));
        });
    }

    [Test]
    public void Parse_CacheExtraArguments_ReportsError()
    {
        Assert.That(Parse("cache stats extra").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Cache_UnknownSubcommand"));
    }

    [Test]
    public void Parse_TaskWithoutSubcommand_ReportsError()
    {
        Assert.That(Parse("task").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Task_MissingSubcommand"));
    }

    [Test]
    public void Parse_TaskUnknownSubcommand_ReportsError()
    {
        Assert.That(Parse("task frobnicate").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Task_UnknownSubcommand"));
    }

    [Test]
    public void Parse_PluginWithoutSubcommand_ReportsError()
    {
        Assert.That(Parse("plugin").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Plugin_MissingSubcommand"));
    }

    [Test]
    public void Parse_PluginUnknownSubcommand_ReportsError()
    {
        Assert.That(Parse("plugin frobnicate").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Plugin_UnknownSubcommand"));
    }

    [Test]
    public void Parse_StaffWithoutQuery_ReportsMissingArgument()
    {
        ConsoleCommandParseResult result = Parse("staff");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Staff));
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Staff_MissingArg"));
        });
    }

    [Test]
    public void Parse_ErrorsWithTooManyArguments_ReportsError()
    {
        Assert.That(Parse("errors 1 2").ErrorKey,
            Is.EqualTo("ConsolePage_Parse_Errors_TooManyArgs"));
    }

    [Test]
    public void Parse_ErrorsWithNonNumericCount_ReportsError()
    {
        ConsoleCommandParseResult result = Parse("errors abc");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Errors));
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_Errors_InvalidCount"));
            Assert.That(result.ErrorArgs, Is.EqualTo(new[] { "abc" }));
        });
    }

    #endregion

    #region errors 条数夹逼

    [TestCase("errors", "10")]
    [TestCase("errors 5", "5")]
    [TestCase("errors 0", "1")]
    [TestCase("errors -3", "1")]
    [TestCase("errors 50", "50")]
    [TestCase("errors 999", "50")]
    public void Parse_ErrorsCount_IsDefaultedAndClamped(string input, string expected)
    {
        ConsoleCommandParseResult result = Parse(input);

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Errors));
            Assert.That(result.ErrorKey, Is.Null);
            Assert.That(result.Args, Is.EqualTo(new[] { expected }));
        });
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
            Assert.That(Parse(string.Empty).ErrorKey, Is.Null);
            Assert.That(Parse("   ").Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(Parse("   ").ErrorKey, Is.Null);
            Assert.That(Parse("\t").ErrorKey, Is.Null);
        });
    }

    [Test]
    public void Parse_UnknownCommand_ReportsErrorWithHelpUsage()
    {
        ConsoleCommandParseResult result = Parse("frobnicate");

        Assert.Multiple(() =>
        {
            Assert.That(result.Command, Is.EqualTo(ConsoleCommand.Unknown));
            Assert.That(result.ErrorKey, Is.EqualTo("ConsolePage_Parse_UnknownCommand"));
            Assert.That(result.ErrorArgs, Is.EqualTo(new[] { "frobnicate" }));
            Assert.That(result.UsageKey, Is.EqualTo(ConsoleCommandParser.UsageOf(ConsoleCommand.Help)),
                "未知命令应提示去看 help");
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
            "cache", "cache frobnicate", "task", "plugin", "staff", "errors abc",
            "errors 1 2 3", "errors -999999999999999999999",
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
    public void Parse_StaffQuery_IsPassedThrough()
    {
        Assert.That(Parse("staff \"Key 123\"").Args, Is.EqualTo(new[] { "Key 123" }));
    }

    [Test]
    public void Parse_ExtraArgs_OnNoArgCommands_AreTolerated()
    {
        // help/clear/env/gc/track 不接受参数，但多给了也不该报错（控制台不是编译器）
        Assert.Multiple(() =>
        {
            Assert.That(Parse("help foo").ErrorKey, Is.Null);
            Assert.That(Parse("clear now").ErrorKey, Is.Null);
            Assert.That(Parse("gc foo").ErrorKey, Is.Null);
            Assert.That(Parse("track foo").ErrorKey, Is.Null);
        });
    }

    #endregion

    #region 本地化 key 一致性

    private static readonly string[] ParserErrorKeys =
    [
        "ConsolePage_Parse_Game_MissingArg",
        "ConsolePage_Parse_Config_MissingSubcommand",
        "ConsolePage_Parse_Config_Get_MissingKey",
        "ConsolePage_Parse_Config_Get_TooManyArgs",
        "ConsolePage_Parse_Config_UnknownSubcommand",
        "ConsolePage_Parse_Tray_UnknownSubcommand",
        "ConsolePage_Parse_Notify_MissingSubcommand",
        "ConsolePage_Parse_Notify_UnknownSubcommand",
        "ConsolePage_Parse_Cache_MissingSubcommand",
        "ConsolePage_Parse_Cache_UnknownSubcommand",
        "ConsolePage_Parse_Task_MissingSubcommand",
        "ConsolePage_Parse_Task_UnknownSubcommand",
        "ConsolePage_Parse_Plugin_MissingSubcommand",
        "ConsolePage_Parse_Plugin_UnknownSubcommand",
        "ConsolePage_Parse_Staff_MissingArg",
        "ConsolePage_Parse_Errors_TooManyArgs",
        "ConsolePage_Parse_Errors_InvalidCount",
        "ConsolePage_Parse_UnknownCommand",
    ];

    [Test]
    public void UsageAndErrorKeys_ExistInAllLanguages()
    {
        string[] usageKeys = Enum.GetValues<ConsoleCommand>()
            .Select(ConsoleCommandParser.UsageOf)
            .Where(key => key is not null)
            .Select(key => key!)
            .ToArray();
        string[] expectedKeys = [.. usageKeys, .. ParserErrorKeys];
        string repoRoot = FindRepositoryRoot();

        foreach (string language in new[] { "zh-CN", "en-US", "ja-JP" })
        {
            XDocument resources = XDocument.Load(Path.Combine(repoRoot, "GalgameManager", "Strings", language,
                "Resources.resw"));
            HashSet<string> resourceKeys = resources.Descendants("data")
                .Select(element => (string?)element.Attribute("name"))
                .Where(key => key is not null)
                .Select(key => key!)
                .ToHashSet(StringComparer.Ordinal);
            Assert.That(resourceKeys, Is.SupersetOf(expectedKeys), language);
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GalgameManager", "Views", "ConsolePage.xaml")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("无法定位 PotatoVN 仓库根目录");
    }

    #endregion
}
