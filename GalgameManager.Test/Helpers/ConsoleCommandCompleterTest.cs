using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleCommandCompleter"/> 测试：一级命令、子命令、配置白名单键、
/// 大小写不敏感、多候选公共前缀、无匹配与文本落地。
/// </summary>
[TestFixture]
public class ConsoleCommandCompleterTest
{
    [Test]
    public void GetCandidates_EmptyInput_ReturnsAllTopLevelCommands()
    {
        IReadOnlyList<string> candidates = ConsoleCommandCompleter.GetCandidates(string.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(candidates, Does.Contain("help"));
            Assert.That(candidates, Does.Contain("?"));
            Assert.That(candidates, Does.Contain("config"));
            Assert.That(candidates, Does.Contain("cache"));
            Assert.That(candidates, Does.Contain("errors"));
        });
    }

    [Test]
    public void GetCandidates_TopLevelPrefix_FiltersCandidates()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleCommandCompleter.GetCandidates("he"), Is.EqualTo(new[] { "help" }));
            Assert.That(ConsoleCommandCompleter.GetCandidates("?"), Is.EqualTo(new[] { "?" }));
            Assert.That(ConsoleCommandCompleter.GetCandidates("cl"), Is.EqualTo(new[] { "clear", "cls" }));
            Assert.That(ConsoleCommandCompleter.GetCandidates("c"),
                Does.Contain("config").And.Contain("cache").And.Contain("clear").And.Contain("cls"));
        });
    }

    [Test]
    public void GetCandidates_TopLevelPrefix_IsCaseInsensitive()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleCommandCompleter.GetCandidates("HE"), Is.EqualTo(new[] { "help" }));
            Assert.That(ConsoleCommandCompleter.GetCandidates("Con"), Is.EqualTo(new[] { "config" }));
        });
    }

    [TestCase("config ", new[] { "list", "get" })]
    [TestCase("config g", new[] { "get" })]
    [TestCase("notify ", new[] { "summary", "break" })]
    [TestCase("notify b", new[] { "break" })]
    [TestCase("tray ", new[] { "rebuild" })]
    [TestCase("cache ", new[] { "stats", "clear" })]
    [TestCase("cache st", new[] { "stats" })]
    [TestCase("task ", new[] { "list" })]
    [TestCase("plugin ", new[] { "list" })]
    public void GetCandidates_Subcommands_AreCompleted(string input, string[] expected)
    {
        Assert.That(ConsoleCommandCompleter.GetCandidates(input), Is.EqualTo(expected));
    }

    [Test]
    public void GetCandidates_ConfigGetKey_MatchesWhitelistPrefix()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleCommandCompleter.GetCandidates("config get mem"), Is.EqualTo(new[] { "memoryImprove" }));
            Assert.That(ConsoleCommandCompleter.GetCandidates("config get MEM"), Is.EqualTo(new[] { "memoryImprove" }));
            Assert.That(ConsoleCommandCompleter.GetCandidates("config get add"), Is.EqualTo(new[] { "addGameToTop" }));
        });
    }

    [Test]
    public void GetCandidates_ConfigListPrefix_MatchesWhitelistPrefix()
    {
        IReadOnlyList<string> candidates = ConsoleCommandCompleter.GetCandidates("config list not");

        Assert.That(candidates, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (string candidate in candidates)
                Assert.That(candidate, Does.StartWith("not").IgnoreCase);
            Assert.That(candidates, Does.Contain("notifyPlayTimeSummary"));
        });
    }

    [Test]
    public void GetCandidates_ConfigGetEmptyPrefix_ReturnsAllWhitelistKeys()
    {
        Assert.That(ConsoleCommandCompleter.GetCandidates("config get "),
            Is.EqualTo(ConsoleConfigKeys.All.Select(key => key.Key).ToArray()));
    }

    [Test]
    public void GetCandidates_NoMatch_ReturnsEmpty()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleCommandCompleter.GetCandidates("zzz"), Is.Empty);
            Assert.That(ConsoleCommandCompleter.GetCandidates("config get zzz"), Is.Empty);
            Assert.That(ConsoleCommandCompleter.GetCandidates("game foo"), Is.Empty);
            Assert.That(ConsoleCommandCompleter.GetCandidates("config get memoryImprove "), Is.Empty);
        });
    }

    [Test]
    public void GetCommonPrefix_ComputesLongestSharedPrefix()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleCommandCompleter.GetCommonPrefix(["config", "cache", "clear"]), Is.EqualTo("c"));
            Assert.That(ConsoleCommandCompleter.GetCommonPrefix(["list", "get"]), Is.EqualTo(string.Empty));
            Assert.That(ConsoleCommandCompleter.GetCommonPrefix(["memoryImprove"]), Is.EqualTo("memoryImprove"));
            Assert.That(ConsoleCommandCompleter.GetCommonPrefix([]), Is.EqualTo(string.Empty));
            Assert.That(ConsoleCommandCompleter.GetCommonPrefix(["Clear", "cls"]), Is.EqualTo("Cl"));
        });
    }

    [Test]
    public void ApplyCandidate_ReplacesCurrentTokenAndAppendsSpace()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleCommandCompleter.ApplyCandidate(string.Empty, "help"), Is.EqualTo("help "));
            Assert.That(ConsoleCommandCompleter.ApplyCandidate("he", "help"), Is.EqualTo("help "));
            Assert.That(ConsoleCommandCompleter.ApplyCandidate("config g", "get"), Is.EqualTo("config get "));
            Assert.That(ConsoleCommandCompleter.ApplyCandidate("config ", "list"), Is.EqualTo("config list "));
            Assert.That(ConsoleCommandCompleter.ApplyCandidate("config get mem", "memoryImprove"),
                Is.EqualTo("config get memoryImprove "));
            Assert.That(ConsoleCommandCompleter.ApplyCandidate("config get MEM", "memoryImprove"),
                Is.EqualTo("config get memoryImprove "));
        });
    }

    [Test]
    public void ReplaceCurrentToken_WithoutSpace_PreservesInputShape()
    {
        Assert.That(ConsoleCommandCompleter.ReplaceCurrentToken("config get mem", "memory", appendSpace: false),
            Is.EqualTo("config get memory"));
    }
}
