using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="GameInsightsHelper"/> 测试：固定 today 注入，覆盖空记录、连续/中断、近 30 天对比、
/// 库内排名、14 天均值判定、热力图分档/闰年、年度累计对比与坏日期容错。
/// </summary>
[TestFixture]
public class GameInsightsHelperTest
{
    private static Dictionary<string, int> Records(params (string Date, int Minutes)[] items)
    {
        Dictionary<string, int> dict = [];
        foreach ((string date, int minutes) in items)
            dict[date] = minutes;
        return dict;
    }

    [Test]
    public void Compute_EmptyRecords_ReturnsEmptyInsights()
    {
        DateTime today = new(2026, 3, 31);
        GameInsightsResult result = GameInsightsHelper.Compute(null, today);

        Assert.Multiple(() =>
        {
            Assert.That(result.HasRecords, Is.False);
            Assert.That(result.TotalMinutes, Is.EqualTo(0));
            Assert.That(result.ValidPlayDays, Is.EqualTo(0));
            Assert.That(result.AveragePerValidDayMinutes, Is.EqualTo(0));
            Assert.That(result.FirstPlayDate, Is.Null);
            Assert.That(result.LastPlayDate, Is.Null);
            Assert.That(result.BusiestDay, Is.Null);
            Assert.That(result.LongestStreakDays, Is.EqualTo(0));
            Assert.That(result.LongestGapDays, Is.EqualTo(0));
            Assert.That(result.LongestGapStart, Is.Null);
            Assert.That(result.ChangePercent, Is.Null);
            Assert.That(result.LibraryRank, Is.EqualTo(0));
            Assert.That(result.LibraryTotalWithRecords, Is.EqualTo(0));
            Assert.That(result.LibrarySharePercent, Is.Null);
            Assert.That(result.Recent14Days, Has.Count.EqualTo(14));
            Assert.That(result.Recent14Days.All(day => day.Minutes == 0 && !day.IsAboveAverage), Is.True);
            Assert.That(result.PeakDay14, Is.Null);
            Assert.That(result.Heatmap.Cells, Has.Count.EqualTo(365));
            Assert.That(result.Heatmap.PlayDays, Is.EqualTo(0));
            Assert.That(result.Cumulative.DayCount, Is.EqualTo(today.DayOfYear));
            Assert.That(result.AvailableYears, Does.Contain(2026));
        });
    }

    [Test]
    public void Compute_SingleDayRecord_ComputesKpis()
    {
        DateTime today = new(2026, 3, 31);
        GameInsightsResult result = GameInsightsHelper.Compute(Records(("2026-03-31", 95)), today);

        Assert.Multiple(() =>
        {
            Assert.That(result.HasRecords, Is.True);
            Assert.That(result.TotalMinutes, Is.EqualTo(95));
            Assert.That(result.ValidPlayDays, Is.EqualTo(1));
            Assert.That(result.AveragePerValidDayMinutes, Is.EqualTo(95));
            Assert.That(result.FirstPlayDate, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(result.LastPlayDate, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(result.BusiestDay!.Date, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(result.BusiestDay.Minutes, Is.EqualTo(95));
            Assert.That(result.LongestStreakDays, Is.EqualTo(1));
            Assert.That(result.LongestStreakStart, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(result.LongestStreakEnd, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(result.LongestGapDays, Is.EqualTo(0));
            Assert.That(result.LongestGapStart, Is.Null);
        });
    }

    [Test]
    public void Compute_StreaksAndGaps_ComputesLongestRunAndGap()
    {
        DateTime today = new(2026, 1, 10);
        GameInsightsResult result = GameInsightsHelper.Compute(Records(
            ("2026-01-01", 10),
            ("2026-01-02", 20),
            ("2026-01-03", 30),
            ("2026-01-08", 40),
            ("2026-01-09", 50)), today);

        Assert.Multiple(() =>
        {
            Assert.That(result.LongestStreakDays, Is.EqualTo(3));
            Assert.That(result.LongestStreakStart, Is.EqualTo(new DateTime(2026, 1, 1)));
            Assert.That(result.LongestStreakEnd, Is.EqualTo(new DateTime(2026, 1, 3)));
            Assert.That(result.LongestGapDays, Is.EqualTo(4));
            Assert.That(result.LongestGapStart, Is.EqualTo(new DateTime(2026, 1, 3)));
            Assert.That(result.LongestGapEnd, Is.EqualTo(new DateTime(2026, 1, 8)));
        });
    }

    [Test]
    public void Compute_RecentVsPrevious30Days_ComputesTotalsAndChange()
    {
        DateTime today = new(2026, 3, 31);
        GameInsightsResult result = GameInsightsHelper.Compute(Records(
            ("2026-03-31", 300),
            ("2026-03-01", 150)), today);

        Assert.Multiple(() =>
        {
            Assert.That(result.Recent30DayMinutes, Is.EqualTo(300));
            Assert.That(result.Previous30DayMinutes, Is.EqualTo(150));
            Assert.That(result.ChangePercent, Is.EqualTo(100).Within(0.001));
        });

        GameInsightsResult noPrevious = GameInsightsHelper.Compute(Records(("2026-03-31", 60)), today);
        Assert.That(noPrevious.ChangePercent, Is.Null);
    }

    [Test]
    public void Compute_LibraryRankAndShare_ComputesAgainstAllGamesWithRecords()
    {
        DateTime today = new(2026, 3, 31);
        Dictionary<string, int> target = Records(("2026-03-31", 50));
        List<IReadOnlyDictionary<string, int>?> library =
        [
            target,
            Records(("2026-03-30", 100)),
            Records(("2026-03-29", 0)),
            null,
        ];

        GameInsightsResult result = GameInsightsHelper.Compute(target, today, library);

        Assert.Multiple(() =>
        {
            Assert.That(result.LibraryRank, Is.EqualTo(2));
            Assert.That(result.LibraryTotalWithRecords, Is.EqualTo(2));
            Assert.That(result.LibraryTotalMinutes, Is.EqualTo(150));
            Assert.That(result.LibrarySharePercent, Is.EqualTo(33.333).Within(0.01));
        });
    }

    [Test]
    public void Compute_Recent14Days_UsesAveragePerValidDayForAboveBelow()
    {
        DateTime today = new(2026, 3, 31);
        GameInsightsResult result = GameInsightsHelper.Compute(Records(
            ("2026-03-31", 120), // 14 天窗口内，高于日均 70
            ("2026-03-26", 30),  // 14 天窗口内，低于日均 70
            ("2026-03-17", 60)), today); // 窗口外（today-14），但参与有效日均

        Assert.Multiple(() =>
        {
            Assert.That(result.ValidPlayDays, Is.EqualTo(3));
            Assert.That(result.AveragePerValidDayMinutes, Is.EqualTo(70));
            Assert.That(result.Recent14Days, Has.Count.EqualTo(14));
            Assert.That(result.Recent14Days[^1].Minutes, Is.EqualTo(120));
            Assert.That(result.Recent14Days[^1].IsAboveAverage, Is.True);
            Assert.That(result.Recent14Days[^6].Minutes, Is.EqualTo(30));
            Assert.That(result.Recent14Days[^6].IsAboveAverage, Is.False);
            Assert.That(result.DaysAboveAverage14, Is.EqualTo(1));
            Assert.That(result.DaysBelowAverage14, Is.EqualTo(1));
            Assert.That(result.PeakDay14!.Date, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(result.PeakDay14.Minutes, Is.EqualTo(120));
        });
    }

    [Test]
    public void BuildHeatmap_LevelsWeekdayGridAndLeapYear()
    {
        Dictionary<string, int> records = Records(
            ("2025-01-01", 10),
            ("2025-01-02", 20),
            ("2025-01-03", 30),
            ("2025-01-04", 40));
        HeatmapYearData heatmap = GameInsightsHelper.BuildHeatmap(records, 2025);

        Assert.Multiple(() =>
        {
            Assert.That(heatmap.Cells, Has.Count.EqualTo(365));
            Assert.That(heatmap.FirstDayOffset, Is.EqualTo(2)); // 2025-01-01 周三
            Assert.That(heatmap.PlayDays, Is.EqualTo(4));
            Assert.That(heatmap.TotalMinutes, Is.EqualTo(100));
            Assert.That(heatmap.LongestStreakDays, Is.EqualTo(4));
            Assert.That(heatmap.LongestStreakStart, Is.EqualTo(new DateTime(2025, 1, 1)));
            Assert.That(heatmap.LongestStreakEnd, Is.EqualTo(new DateTime(2025, 1, 4)));
            Assert.That(heatmap.PeakDay!.Date, Is.EqualTo(new DateTime(2025, 1, 4)));
            Assert.That(heatmap.PeakDay.Minutes, Is.EqualTo(40));
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 1)).Level, Is.EqualTo(1));
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 2)).Level, Is.EqualTo(2));
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 3)).Level, Is.EqualTo(3));
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 4)).Level, Is.EqualTo(4));
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 5)).Level, Is.EqualTo(0));
            // 周一为行 0：2025-01-06 是周一，2025-01-05 是周日
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 6)).WeekRow, Is.EqualTo(0));
            Assert.That(heatmap.Cells.Single(cell => cell.Date == new DateTime(2025, 1, 5)).WeekRow, Is.EqualTo(6));
        });

        HeatmapYearData leap = GameInsightsHelper.BuildHeatmap(records, 2024);
        Assert.That(leap.Cells, Has.Count.EqualTo(366));
    }

    [Test]
    public void Compute_CumulativeComparison_ComparesYearToDateWithPreviousYear()
    {
        DateTime today = new(2026, 3, 31);
        GameInsightsResult result = GameInsightsHelper.Compute(Records(
            ("2026-01-01", 60),
            ("2026-03-31", 120),
            ("2026-12-31", 500), // 今天之后的记录不计入今年累计
            ("2025-01-01", 30),
            ("2025-03-31", 30),
            ("2025-04-01", 999)), today); // 去年同期之后不计入

        Assert.Multiple(() =>
        {
            Assert.That(result.Cumulative.CurrentYear, Is.EqualTo(2026));
            Assert.That(result.Cumulative.PreviousYear, Is.EqualTo(2025));
            Assert.That(result.Cumulative.DayCount, Is.EqualTo(90));
            Assert.That(result.Cumulative.CurrentCumulativeMinutes, Has.Count.EqualTo(90));
            Assert.That(result.Cumulative.PreviousCumulativeMinutes, Has.Count.EqualTo(90));
            Assert.That(result.Cumulative.CurrentCumulativeMinutes[0], Is.EqualTo(60));
            Assert.That(result.Cumulative.PreviousCumulativeMinutes[0], Is.EqualTo(30));
            Assert.That(result.Cumulative.CurrentCumulativeMinutes[^1], Is.EqualTo(180));
            Assert.That(result.Cumulative.PreviousCumulativeMinutes[^1], Is.EqualTo(60));
            Assert.That(result.Cumulative.DifferenceMinutes, Is.EqualTo(120));
        });
    }

    [Test]
    public void Compute_InvalidDatesAndDuplicateNormalizedDates_AreHandledSafely()
    {
        DateTime today = new(2026, 3, 31);
        Dictionary<string, int> records = Records(
            ("not-a-date", 999),
            ("", 888),
            ("   ", 777),
            ("2026-03-31", 0),
            ("2026-03-30", -50),
            ("2026-3-30", 20),
            ("2026-03-30", 30));

        GameInsightsResult result = GameInsightsHelper.Compute(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalMinutes, Is.EqualTo(50));
            Assert.That(result.ValidPlayDays, Is.EqualTo(1));
            Assert.That(result.FirstPlayDate, Is.EqualTo(new DateTime(2026, 3, 30)));
            Assert.That(result.BusiestDay!.Minutes, Is.EqualTo(50));
        });
    }

    [Test]
    public void BuildLastYearHeatmap_CoversRolling365DaysAcrossYearBoundary()
    {
        DateTime today = new(2026, 3, 31);
        Dictionary<string, int> records = Records(
            ("2025-03-31", 999), // 距今天 365 天，窗口外
            ("2025-04-01", 30),  // 窗口起点（today - 364）
            ("2026-03-31", 90)); // 窗口终点（today）

        HeatmapYearData heatmap = GameInsightsHelper.BuildLastYearHeatmap(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(heatmap.RangeMode, Is.EqualTo(HeatmapRangeMode.LastYear));
            Assert.That(heatmap.Granularity, Is.EqualTo(HeatmapGranularity.Day));
            Assert.That(heatmap.StartDate, Is.EqualTo(new DateTime(2025, 4, 1)));
            Assert.That(heatmap.EndDate, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(heatmap.Cells, Has.Count.EqualTo(365));
            Assert.That(heatmap.PlayDays, Is.EqualTo(2));
            Assert.That(heatmap.TotalMinutes, Is.EqualTo(120));
            Assert.That(heatmap.PeakDay!.Date, Is.EqualTo(new DateTime(2026, 3, 31)));
            Assert.That(heatmap.PeakDay.Minutes, Is.EqualTo(90));
        });
    }

    [Test]
    public void BuildAllTimeHeatmap_ShortSpan_StaysDailyAndPadsMonthBoundaries()
    {
        DateTime today = new(2026, 12, 1);
        Dictionary<string, int> records = Records(
            ("2025-10-05", 45),
            ("2025-10-06", 75),
            ("2025-10-20", 30));

        HeatmapYearData heatmap = GameInsightsHelper.BuildAllTimeHeatmap(records, today);

        Assert.Multiple(() =>
        {
            Assert.That(heatmap.RangeMode, Is.EqualTo(HeatmapRangeMode.AllTime));
            Assert.That(heatmap.Granularity, Is.EqualTo(HeatmapGranularity.Day));
            Assert.That(heatmap.StartDate, Is.EqualTo(new DateTime(2025, 10, 1)));
            Assert.That(heatmap.EndDate, Is.EqualTo(new DateTime(2025, 10, 31)));
            Assert.That(heatmap.Cells, Has.Count.EqualTo(31));
            Assert.That(heatmap.PlayDays, Is.EqualTo(3));
            Assert.That(heatmap.TotalMinutes, Is.EqualTo(150));
            Assert.That(heatmap.LongestStreakDays, Is.EqualTo(2));
        });
    }

    [Test]
    public void BuildAllTimeHeatmap_MediumMultiYearSpan_CompressesByWeek()
    {
        DateTime today = new(2026, 12, 1);
        Dictionary<string, int> records = Records(
            ("2024-02-05", 60), // 同周周一
            ("2024-02-06", 40), // 同周周二
            ("2026-08-10", 200));

        HeatmapYearData heatmap = GameInsightsHelper.BuildAllTimeHeatmap(records, today);
        HeatmapCell febWeek = heatmap.Cells.Single(
            c => c.Date <= new DateTime(2024, 2, 5) && c.EndDate >= new DateTime(2024, 2, 6));
        HeatmapCell augWeek = heatmap.Cells.Single(
            c => c.Date <= new DateTime(2026, 8, 10) && c.EndDate >= new DateTime(2026, 8, 10));

        Assert.Multiple(() =>
        {
            Assert.That(heatmap.RangeMode, Is.EqualTo(HeatmapRangeMode.AllTime));
            Assert.That(heatmap.Granularity, Is.EqualTo(HeatmapGranularity.Week));
            Assert.That(heatmap.RowYears, Is.EqualTo(new[] { 2024, 2025, 2026 }));
            Assert.That(heatmap.PlayDays, Is.EqualTo(3));
            Assert.That(heatmap.TotalMinutes, Is.EqualTo(300));
            Assert.That(heatmap.LongestStreakDays, Is.EqualTo(2));
            Assert.That(heatmap.PeakDay!.Date, Is.EqualTo(new DateTime(2026, 8, 10)));
            Assert.That(febWeek.Minutes, Is.EqualTo(100));
            Assert.That(febWeek.ActiveDays, Is.EqualTo(2));
            Assert.That(febWeek.Level, Is.EqualTo(2));
            Assert.That(augWeek.Minutes, Is.EqualTo(200));
            Assert.That(augWeek.ActiveDays, Is.EqualTo(1));
            Assert.That(augWeek.Level, Is.EqualTo(4));
        });
    }

    [Test]
    public void BuildAllTimeHeatmap_LongMultiYearSpan_CompressesByMonth()
    {
        DateTime today = new(2026, 12, 1);
        Dictionary<string, int> records = Records(
            ("2019-05-01", 30),
            ("2019-05-15", 90),
            ("2026-11-20", 240));

        HeatmapYearData heatmap = GameInsightsHelper.BuildAllTimeHeatmap(records, today);
        HeatmapCell may2019 = heatmap.Cells.Single(c => c.Date == new DateTime(2019, 5, 1));
        HeatmapCell nov2026 = heatmap.Cells.Single(c => c.Date == new DateTime(2026, 11, 1));

        Assert.Multiple(() =>
        {
            Assert.That(heatmap.RangeMode, Is.EqualTo(HeatmapRangeMode.AllTime));
            Assert.That(heatmap.Granularity, Is.EqualTo(HeatmapGranularity.Month));
            Assert.That(heatmap.RowYears, Has.Count.EqualTo(8));
            Assert.That(heatmap.WeekCount, Is.EqualTo(12));
            Assert.That(heatmap.Cells, Has.Count.EqualTo(8 * 12));
            Assert.That(heatmap.PlayDays, Is.EqualTo(3));
            Assert.That(heatmap.TotalMinutes, Is.EqualTo(360));
            Assert.That(may2019.Minutes, Is.EqualTo(120));
            Assert.That(may2019.ActiveDays, Is.EqualTo(2));
            Assert.That(may2019.Level, Is.EqualTo(2));
            Assert.That(nov2026.Minutes, Is.EqualTo(240));
            Assert.That(nov2026.ActiveDays, Is.EqualTo(1));
            Assert.That(nov2026.Level, Is.EqualTo(4));
        });
    }

    [Test]
    public void BuildAllTimeHeatmap_EmptyRecords_ReturnsSafeEmptyResult()
    {
        HeatmapYearData heatmap = GameInsightsHelper.BuildAllTimeHeatmap(null, new DateTime(2026, 6, 1));

        Assert.Multiple(() =>
        {
            Assert.That(heatmap.RangeMode, Is.EqualTo(HeatmapRangeMode.AllTime));
            Assert.That(heatmap.Cells, Is.Empty);
            Assert.That(heatmap.PlayDays, Is.EqualTo(0));
        });
    }
}
