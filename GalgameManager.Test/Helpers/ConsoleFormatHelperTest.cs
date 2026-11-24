using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleFormatHelper"/> 测试。<br/>
/// 两个方法都是控制台页现场暴露出来的缺陷的产物，所以用例直接钉死当时的错误输出：
/// <see cref="ConsoleFormatHelper.FormatWallClock"/> 曾经被整分钟取整的
/// <c>FormatDuration</c> 复用，秒级计时条钉在同一分钟上看不出在走；
/// <see cref="ConsoleFormatHelper.FormatFileSize"/> 曾经用整数除法
/// <c>bytes / (1024 * 1024)</c>，几百 KB 被截成 <c>0 MB</c>。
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
}
