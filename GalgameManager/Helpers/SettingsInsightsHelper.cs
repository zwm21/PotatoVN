namespace GalgameManager.Helpers;

/// <summary>
/// 设置页右侧洞察面板的纯托管聚合结果。<br/>
/// 所有"今天"都由调用方注入，保证测试 100% 确定性；不依赖 WinRT / DI。
/// </summary>
public sealed class SettingsInsightsResult
{
    public int Recent30DayTotalMinutes { get; init; }
    public double Recent30DayAverageMinutes { get; init; }
    public int Previous30DayTotalMinutes { get; init; }
    public double Previous30DayAverageMinutes { get; init; }
    public double AverageDeltaMinutes { get; init; }
    /// <summary>较前 30 天日均变化百分比；前 30 天无有效记录时为 null。</summary>
    public double? ChangePercent { get; init; }
    public int TotalMinutes { get; init; }
    /// <summary>近 30 天每日分钟数，按时间正序（下标 0 = 今天 - 29 天）。</summary>
    public IReadOnlyList<double> DailySeries { get; init; } = [];
    /// <summary>近 30 天每日分钟数的累加 running sum（与 <see cref="DailySeries"/> 等长）。</summary>
    public IReadOnlyList<double> CumulativeDailySeries { get; init; } = [];
    /// <summary>近 12 周周一至周日日均分钟数（下标 0 = 周一）。</summary>
    public IReadOnlyList<double> WeekdayAverageMinutes { get; init; } = [];
    public int BusiestWeekdayIndex { get; init; } = -1;
    public double BusiestWeekdayAverageMinutes { get; init; }
    public bool HasData { get; init; }
}

/// <summary>
/// 设置页洞察数据的纯统计逻辑：近 30 天日均/总计/环比、30 天每日序列（sparkline）、
/// 近 12 周星期归桶（雷达图）与最忙星期摘要。<br/>
/// 日期解析复用 <see cref="Utils.TryParseDateGuessCulture"/>，异常/空日期安全跳过。
/// </summary>
public static class SettingsInsightsHelper
{
    public const int RecentWindowDays = 30;
    public const int RhythmWeeks = 12;
    public const int WeekdayCount = 7;

    public static SettingsInsightsResult Compute(IEnumerable<KeyValuePair<string, int>> records, DateTime today)
    {
        Dictionary<DateTime, int> daily = new();
        if (records is not null)
        {
            foreach (KeyValuePair<string, int> pair in records)
            {
                if (pair.Value <= 0) continue;
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                DateTime parsed;
                try
                {
                    parsed = Utils.TryParseDateGuessCulture(pair.Key);
                }
                catch (Exception)
                {
                    continue;
                }
                if (parsed == DateTime.MinValue) continue;
                DateTime date = parsed.Date;
                daily[date] = daily.TryGetValue(date, out int existing) ? existing + pair.Value : pair.Value;
            }
        }

        DateTime todayDate = today.Date;
        DateTime recentStart = todayDate.AddDays(-(RecentWindowDays - 1));
        DateTime previousEnd = recentStart.AddDays(-1);
        DateTime previousStart = previousEnd.AddDays(-(RecentWindowDays - 1));

        int totalMinutes = 0;
        int recentTotal = 0;
        int previousTotal = 0;
        foreach (KeyValuePair<DateTime, int> pair in daily)
        {
            totalMinutes += pair.Value;
            if (pair.Key >= recentStart && pair.Key <= todayDate)
                recentTotal += pair.Value;
            else if (pair.Key >= previousStart && pair.Key <= previousEnd)
                previousTotal += pair.Value;
        }

        double[] dailySeries = new double[RecentWindowDays];
        double[] cumulativeSeries = new double[RecentWindowDays];
        double runningTotal = 0;
        for (int i = 0; i < RecentWindowDays; i++)
        {
            DateTime date = recentStart.AddDays(i);
            double minutes = daily.TryGetValue(date, out int value) ? value : 0;
            dailySeries[i] = minutes;
            runningTotal += minutes;
            cumulativeSeries[i] = runningTotal;
        }

        int rhythmDays = RhythmWeeks * WeekdayCount;
        DateTime rhythmStart = todayDate.AddDays(-(rhythmDays - 1));
        double[] weekdaySums = new double[WeekdayCount];
        int[] weekdayCounts = new int[WeekdayCount];
        for (int i = 0; i < rhythmDays; i++)
        {
            DateTime date = rhythmStart.AddDays(i);
            int index = ToMondayBasedWeekday(date.DayOfWeek);
            weekdayCounts[index]++;
            if (daily.TryGetValue(date, out int minutes))
                weekdaySums[index] += minutes;
        }

        double[] weekdayAverages = new double[WeekdayCount];
        for (int i = 0; i < WeekdayCount; i++)
            weekdayAverages[i] = weekdayCounts[i] > 0 ? weekdaySums[i] / weekdayCounts[i] : 0;

        int busiestIndex = -1;
        double busiestAverage = 0;
        for (int i = 0; i < WeekdayCount; i++)
        {
            if (weekdayAverages[i] > busiestAverage)
            {
                busiestAverage = weekdayAverages[i];
                busiestIndex = i;
            }
        }

        double recentAverage = recentTotal / (double)RecentWindowDays;
        double previousAverage = previousTotal / (double)RecentWindowDays;
        double? changePercent = previousAverage > 0
            ? (recentAverage - previousAverage) / previousAverage * 100
            : null;

        return new SettingsInsightsResult
        {
            Recent30DayTotalMinutes = recentTotal,
            Recent30DayAverageMinutes = recentAverage,
            Previous30DayTotalMinutes = previousTotal,
            Previous30DayAverageMinutes = previousAverage,
            AverageDeltaMinutes = recentAverage - previousAverage,
            ChangePercent = changePercent,
            TotalMinutes = totalMinutes,
            DailySeries = dailySeries,
            CumulativeDailySeries = cumulativeSeries,
            WeekdayAverageMinutes = weekdayAverages,
            BusiestWeekdayIndex = busiestIndex,
            BusiestWeekdayAverageMinutes = busiestAverage,
            HasData = totalMinutes > 0,
        };
    }

    /// <summary>把 <see cref="DayOfWeek"/>（周日=0）映射为周一=0 .. 周日=6。</summary>
    public static int ToMondayBasedWeekday(DayOfWeek dayOfWeek) => ((int)dayOfWeek + 6) % WeekdayCount;
}
