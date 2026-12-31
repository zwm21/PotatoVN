using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="SettingsInsightsHelper"/> 测试：固定 today 注入，覆盖空数据、近 30 天 vs 前 30 天、
/// 12 周星期归桶、跨年与坏日期容错。
/// </summary>
[TestFixture]
public class SettingsInsightsHelperTest
{
    private static KeyValuePair<string, int> Record(string date, int minutes) => new(date, minutes);

    [Test]
    public void Compute_EmptyRecords_ReturnsEmptyInsights()
    {
        SettingsInsightsResult result = SettingsInsightsHelper.Compute([], new DateTime(2026, 3, 31));

        Assert.Multiple(() =>
        {
            Assert.That(result.HasData, Is.False);
            Assert.That(result.TotalMinutes, Is.EqualTo(0));
            Assert.That(result.Recent30DayTotalMinutes, Is.EqualTo(0));
            Assert.That(result.Recent30DayAverageMinutes, Is.EqualTo(0));
            Assert.That(result.ChangePercent, Is.Null);
            Assert.That(result.DailySeries, Has.Count.EqualTo(30));
            Assert.That(result.DailySeries.All(v => v == 0), Is.True);
            Assert.That(result.CumulativeDailySeries, Has.Count.EqualTo(30));
            Assert.That(result.CumulativeDailySeries.All(v => v == 0), Is.True);
            Assert.That(result.WeekdayAverageMinutes, Has.Count.EqualTo(7));
            Assert.That(result.WeekdayAverageMinutes.All(v => v == 0), Is.True);
            Assert.That(result.BusiestWeekdayIndex, Is.EqualTo(-1));
        });
    }

    [Test]
    public void Compute_RecentVsPrevious30Days_ComputesAverageAndChange()
    {
        DateTime today = new(2026, 3, 31);
        List<KeyValuePair<string, int>> records =
        [
            Record("2026-03-31", 300), // 近 30 天窗口内
            Record("2026-03-01", 150), // 前 30 天窗口内（近 30 天窗口从 03-02 开始）
        ];

        SettingsInsightsResult result = SettingsInsightsHelper.Compute(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(result.Recent30DayTotalMinutes, Is.EqualTo(300));
            Assert.That(result.Recent30DayAverageMinutes, Is.EqualTo(10));
            Assert.That(result.Previous30DayTotalMinutes, Is.EqualTo(150));
            Assert.That(result.Previous30DayAverageMinutes, Is.EqualTo(5));
            Assert.That(result.AverageDeltaMinutes, Is.EqualTo(5));
            Assert.That(result.ChangePercent, Is.EqualTo(100).Within(0.001));
            Assert.That(result.TotalMinutes, Is.EqualTo(450));
            Assert.That(result.HasData, Is.True);
            Assert.That(result.DailySeries[29], Is.EqualTo(300));
            Assert.That(result.DailySeries[0], Is.EqualTo(0));
            Assert.That(result.CumulativeDailySeries, Has.Count.EqualTo(30));
            Assert.That(result.CumulativeDailySeries[0], Is.EqualTo(0));
            Assert.That(result.CumulativeDailySeries[28], Is.EqualTo(0));
            Assert.That(result.CumulativeDailySeries[29], Is.EqualTo(300));
        });
    }

    [Test]
    public void Compute_NoPreviousWindow_ChangePercentIsNull()
    {
        DateTime today = new(2026, 3, 31);
        SettingsInsightsResult result = SettingsInsightsHelper.Compute([Record("2026-03-31", 30)], today);

        Assert.Multiple(() =>
        {
            Assert.That(result.Recent30DayAverageMinutes, Is.EqualTo(1));
            Assert.That(result.Previous30DayAverageMinutes, Is.EqualTo(0));
            Assert.That(result.ChangePercent, Is.Null);
        });
    }

    [Test]
    public void Compute_WeekdayBuckets_AggregatesTwelveWeeksAndFindsBusiest()
    {
        // 2026-01-05 是周一；固定 today 为 2026-03-29（周日），窗口正好覆盖 2026-01-05 .. 2026-03-29
        DateTime today = new(2026, 3, 29);
        List<KeyValuePair<string, int>> records = [];
        for (int week = 0; week < 12; week++)
        {
            DateTime monday = new DateTime(2026, 1, 5).AddDays(week * 7);
            records.Add(Record(monday.ToString("yyyy-MM-dd"), 60)); // 每周一 60 分钟
            DateTime friday = monday.AddDays(4);
            records.Add(Record(friday.ToString("yyyy-MM-dd"), 120)); // 每周五 120 分钟
        }

        SettingsInsightsResult result = SettingsInsightsHelper.Compute(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(result.WeekdayAverageMinutes[0], Is.EqualTo(60)); // 周一
            Assert.That(result.WeekdayAverageMinutes[4], Is.EqualTo(120)); // 周五
            Assert.That(result.WeekdayAverageMinutes[1], Is.EqualTo(0)); // 周二
            Assert.That(result.BusiestWeekdayIndex, Is.EqualTo(4));
            Assert.That(result.BusiestWeekdayAverageMinutes, Is.EqualTo(120));
        });
    }

    [Test]
    public void Compute_CrossYearWindow_HandlesDecemberAndJanuary()
    {
        DateTime today = new(2026, 1, 10);
        List<KeyValuePair<string, int>> records =
        [
            Record("2025-12-31", 100),
            Record("2026-01-10", 200),
        ];

        SettingsInsightsResult result = SettingsInsightsHelper.Compute(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalMinutes, Is.EqualTo(300));
            Assert.That(result.Recent30DayTotalMinutes, Is.EqualTo(300));
            Assert.That(result.DailySeries[29], Is.EqualTo(200));
            // 2025-12-31 位于近 30 天窗口内（今天 - 29 天 = 2025-12-12）
            Assert.That(result.DailySeries[19], Is.EqualTo(100));
        });
    }

    [Test]
    public void Compute_InvalidAndEmptyDates_AreSafelySkipped()
    {
        DateTime today = new(2026, 3, 31);
        List<KeyValuePair<string, int>> records =
        [
            Record("not-a-date", 999),
            Record("", 888),
            Record("   ", 777),
            Record("2026-03-31", 0),
            Record("2026-03-31", -50),
            Record("2026-03-30", 45),
        ];

        SettingsInsightsResult result = SettingsInsightsHelper.Compute(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalMinutes, Is.EqualTo(45));
            Assert.That(result.Recent30DayTotalMinutes, Is.EqualTo(45));
            Assert.That(result.HasData, Is.True);
        });
    }

    [Test]
    public void Compute_DuplicateDateKeys_AreSummed()
    {
        DateTime today = new(2026, 3, 31);
        List<KeyValuePair<string, int>> records =
        [
            Record("2026-03-31", 10),
            Record("2026-3-31", 20),
        ];

        SettingsInsightsResult result = SettingsInsightsHelper.Compute(records, today);

        Assert.That(result.Recent30DayTotalMinutes, Is.EqualTo(30));
    }
}
