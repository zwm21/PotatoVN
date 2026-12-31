using GalgameManager.Helpers;
using Serilog.Events;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleFormatHelper"/> 测试。<br/>
/// 三个方法都是控制台页现场暴露出来的缺陷的产物，所以用例直接钉死当时的错误输出：
/// <see cref="ConsoleFormatHelper.FormatWallClock"/> 曾经被整分钟取整的
/// <c>FormatDuration</c> 复用，秒级计时条钉在同一分钟上看不出在走；
/// <see cref="ConsoleFormatHelper.FormatFileSize"/> 曾经用整数除法
/// <c>bytes / (1024 * 1024)</c>，几百 KB 被截成 <c>0 MB</c>；
/// <see cref="ConsoleFormatHelper.ResolveAppearance"/> 曾经把三种命令回显压成同一档
/// <c>Command</c>，导致实机上 <c>IN</c>/<c>OUT</c>/<c>ERR</c> 三个标签共用一个青绿色，
/// 命令打错时用户看不出哪一行是报错。
/// </summary>
[TestFixture]
public class ConsoleFormatHelperTest
{
    #region FormatWallClock

    [Test]
    public void FormatWallClock_Zero_IsAllZeroes()
    {
        Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.Zero), Is.EqualTo("00:00:00"));
    }

    [Test]
    public void FormatWallClock_Negative_ClampsToZero()
    {
        // 时钟被回拨、或 DateTime.Now - StartTime 出现负差时不能显示 -00:00:01，
        // 那会让人以为软件坏了。
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromSeconds(-1)), Is.EqualTo("00:00:00"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromHours(-5)), Is.EqualTo("00:00:00"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.MinValue), Is.EqualTo("00:00:00"));
        });
    }

    [Test]
    public void FormatWallClock_SubMinute_PadsEachField()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromSeconds(1)), Is.EqualTo("00:00:01"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromSeconds(9)), Is.EqualTo("00:00:09"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromSeconds(59)), Is.EqualTo("00:00:59"));
        });
    }

    [Test]
    public void FormatWallClock_MinutesAndHours_ArePadded()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromSeconds(65)), Is.EqualTo("00:01:05"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromMinutes(1)), Is.EqualTo("00:01:00"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.FromMinutes(59)), Is.EqualTo("00:59:00"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(new TimeSpan(1, 2, 3)), Is.EqualTo("01:02:03"));
        });
    }

    [Test]
    public void FormatWallClock_Beyond24Hours_DoesNotFoldIntoDays()
    {
        // 排障时要一眼看出「这个进程跑了多久」，折成 1d 01:10:05 反而要多算一步。
        // TimeSpan.MaxValue 期望值不写死常量——它约等于 10675199 天，乘 24 得到的小时数
        // 手算极易错；直接按「TotalHours 取整 + Minutes + Seconds」自洽推导，
        // 这样断言钉住的是「不折成天数」这个性质，而不是某个易错的魔法数字。
        long expectedHours = (long)TimeSpan.MaxValue.TotalHours;
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatWallClock(new TimeSpan(25, 10, 5)), Is.EqualTo("25:10:05"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(new TimeSpan(100, 0, 0)), Is.EqualTo("100:00:00"));
            Assert.That(ConsoleFormatHelper.FormatWallClock(TimeSpan.MaxValue),
                Is.EqualTo($"{expectedHours:00}:{TimeSpan.MaxValue.Minutes:00}:{TimeSpan.MaxValue.Seconds:00}"));
        });
    }

    [Test]
    public void FormatWallClock_MillisecondsAreDropped()
    {
        // 计时条只到秒；毫秒在这里是噪声，且 TimeSpan.Seconds 本身不含毫秒部分
        Assert.That(ConsoleFormatHelper.FormatWallClock(new TimeSpan(0, 0, 0, 1, 999)), Is.EqualTo("00:00:01"));
    }

    #endregion

    #region FormatFileSize

    [Test]
    public void FormatFileSize_Bytes_BelowOneKiB()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatFileSize(0), Is.EqualTo("0 B"));
            Assert.That(ConsoleFormatHelper.FormatFileSize(1), Is.EqualTo("1 B"));
            Assert.That(ConsoleFormatHelper.FormatFileSize(512), Is.EqualTo("512 B"));
            Assert.That(ConsoleFormatHelper.FormatFileSize(1023), Is.EqualTo("1023 B"));
        });
    }

    [Test]
    public void FormatFileSize_KiloBytes_OneDecimal()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatFileSize(1024), Is.EqualTo("1.0 KB"));
            Assert.That(ConsoleFormatHelper.FormatFileSize(1536), Is.EqualTo("1.5 KB"));
            Assert.That(ConsoleFormatHelper.FormatFileSize(245 * 1024), Is.EqualTo("245.0 KB"));
            // 曾经被整数除法截成 0 MB 的那一档
            Assert.That(ConsoleFormatHelper.FormatFileSize(1024 * 1024 - 1), Is.EqualTo("1024.0 KB"));
        });
    }

    [Test]
    public void FormatFileSize_MegaBytes_TwoDecimals()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.FormatFileSize(1024 * 1024), Is.EqualTo("1.00 MB"));
            Assert.That(ConsoleFormatHelper.FormatFileSize((long)(1.25 * 1024 * 1024)), Is.EqualTo("1.25 MB"));
            Assert.That(ConsoleFormatHelper.FormatFileSize(10 * 1024 * 1024), Is.EqualTo("10.00 MB"));
        });
    }

    [Test]
    public void FormatFileSize_Negative_TreatedAsZero()
    {
        Assert.That(ConsoleFormatHelper.FormatFileSize(-1), Is.EqualTo("0 B"));
    }

    #endregion

    #region ResolveAppearance

    private static ConsoleLogEntry Log(LogEventLevel level)
        => new(1, DateTime.Now, level, ConsoleEntryKind.Log, "msg", null);

    private static ConsoleLogEntry Cmd(ConsoleEntryKind kind)
        => new(1, DateTime.Now, LogEventLevel.Information, kind, "msg", null);

    [Test]
    public void ResolveAppearance_CommandInput_IsBlueAndTaggedIn()
    {
        (string tag, ConsoleEntryAppearance appearance) =
            ConsoleFormatHelper.ResolveAppearance(Cmd(ConsoleEntryKind.CommandInput));

        Assert.Multiple(() =>
        {
            Assert.That(tag, Is.EqualTo("IN "));
            Assert.That(appearance, Is.EqualTo(ConsoleEntryAppearance.CommandInput));
        });
    }

    [Test]
    public void ResolveAppearance_CommandOutput_IsTealAndTaggedOut()
    {
        (string tag, ConsoleEntryAppearance appearance) =
            ConsoleFormatHelper.ResolveAppearance(Cmd(ConsoleEntryKind.CommandOutput));

        Assert.Multiple(() =>
        {
            Assert.That(tag, Is.EqualTo("OUT"));
            Assert.That(appearance, Is.EqualTo(ConsoleEntryAppearance.CommandOutput));
        });
    }

    [Test]
    public void ResolveAppearance_CommandError_SharesErrorAppearanceAndErrTagWithLogError()
    {
        // 核心约束：命令执行失败与日志报错语义一致，必须同档（Error）同标签（"ERR"）。
        // 曾经的实现给命令回显单开一档 Command，结果三种命令回显共用一个青绿色，
        // 用户在深色模式下完全看不出哪一行是报错。
        (string cmdTag, ConsoleEntryAppearance cmdAppearance) =
            ConsoleFormatHelper.ResolveAppearance(Cmd(ConsoleEntryKind.CommandError));
        (string logErrorTag, ConsoleEntryAppearance logErrorAppearance) =
            ConsoleFormatHelper.ResolveAppearance(Log(LogEventLevel.Error));
        (string logFatalTag, ConsoleEntryAppearance logFatalAppearance) =
            ConsoleFormatHelper.ResolveAppearance(Log(LogEventLevel.Fatal));

        Assert.Multiple(() =>
        {
            Assert.That(cmdAppearance, Is.EqualTo(ConsoleEntryAppearance.Error));
            Assert.That(cmdTag, Is.EqualTo("ERR"));
            Assert.That(cmdAppearance, Is.EqualTo(logErrorAppearance),
                "命令错误与日志 Error 必须是同一档");
            Assert.That(cmdAppearance, Is.EqualTo(logFatalAppearance),
                "命令错误与日志 Fatal 必须是同一档");
            Assert.That(cmdTag, Is.EqualTo(logErrorTag),
                "命令错误与日志 Error 必须是同一标签");
            Assert.That(cmdTag, Is.EqualTo(logFatalTag),
                "命令错误与日志 Fatal 必须是同一标签");
        });
    }

    [TestCase(LogEventLevel.Verbose, "DBG", ConsoleEntryAppearance.Debug)]
    [TestCase(LogEventLevel.Debug, "DBG", ConsoleEntryAppearance.Debug)]
    [TestCase(LogEventLevel.Information, "INF", ConsoleEntryAppearance.Info)]
    [TestCase(LogEventLevel.Warning, "WRN", ConsoleEntryAppearance.Warning)]
    [TestCase(LogEventLevel.Error, "ERR", ConsoleEntryAppearance.Error)]
    [TestCase(LogEventLevel.Fatal, "ERR", ConsoleEntryAppearance.Error)]
    public void ResolveAppearance_LogLevels_MapToExpectedTagAndAppearance(
        LogEventLevel level, string expectedTag, ConsoleEntryAppearance expectedAppearance)
    {
        (string tag, ConsoleEntryAppearance appearance) = ConsoleFormatHelper.ResolveAppearance(Log(level));

        Assert.Multiple(() =>
        {
            Assert.That(tag, Is.EqualTo(expectedTag));
            Assert.That(appearance, Is.EqualTo(expectedAppearance));
        });
    }

    [Test]
    public void ResolveAppearance_AllTags_AreAtMostThreeChars()
    {
        // 行首标签区是固定宽度，超宽的标签会把 Message 列挤歪
        ConsoleEntryKind[] kinds =
        [
            ConsoleEntryKind.CommandInput, ConsoleEntryKind.CommandOutput, ConsoleEntryKind.CommandError,
        ];
        LogEventLevel[] levels =
        [
            LogEventLevel.Verbose, LogEventLevel.Debug, LogEventLevel.Information,
            LogEventLevel.Warning, LogEventLevel.Error, LogEventLevel.Fatal,
        ];

        Assert.Multiple(() =>
        {
            foreach (ConsoleEntryKind kind in kinds)
                Assert.That(ConsoleFormatHelper.ResolveAppearance(Cmd(kind)).Tag.Length,
                    Is.LessThanOrEqualTo(ConsoleFormatHelper.TagWidth), $"{kind} 标签超宽");
            foreach (LogEventLevel level in levels)
                Assert.That(ConsoleFormatHelper.ResolveAppearance(Log(level)).Tag.Length,
                    Is.LessThanOrEqualTo(ConsoleFormatHelper.TagWidth), $"{level} 标签超宽");
        });
    }

    [Test]
    public void ResolveAppearance_NullEntry_Throws()
    {
        // 纯函数也要守住边界：调用方是每 250ms 跑一次的刷新循环，
        // 静默返回默认值会把 bug 藏成「偶发缺一行」。
        Assert.Throws<ArgumentNullException>(() => ConsoleFormatHelper.ResolveAppearance(null!));
    }

    #endregion

    #region RedactUserPaths

    [Test]
    public void RedactUserPaths_ReplacesProfileAndUserDirectory()
    {
        const string text = @"LogDir: C:\Users\Alice\AppData\Local\PotatoVN\Logs" + "\n" +
                            @"Other: D:\Users\Alice\data\n" +
                            "Literal: %USERPROFILE%\\AppData";

        string redacted = ConsoleFormatHelper.RedactUserPaths(text, @"C:\Users\Alice", "Alice");

        Assert.Multiple(() =>
        {
            Assert.That(redacted, Does.Not.Contain("Alice"));
            Assert.That(redacted, Does.Contain(@"<USER>\AppData\Local\PotatoVN\Logs"));
            Assert.That(redacted, Does.Contain(@"D:\Users\<USER>\data"));
            Assert.That(redacted, Does.Contain("Literal: <USER>\\AppData"));
        });
    }

    [Test]
    public void RedactUserPaths_DoesNotReplaceUserNamePrefix()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleFormatHelper.RedactUserPaths(@"C:\Users\Alice2\data", @"C:\Users\Alice", "Alice"),
                Is.EqualTo(@"C:\Users\Alice2\data"));
            Assert.That(ConsoleFormatHelper.RedactUserPaths("/Users/Alice2/data", "/Users/Alice", "Alice"),
                Is.EqualTo("/Users/Alice2/data"));
        });
    }

    #endregion
}
