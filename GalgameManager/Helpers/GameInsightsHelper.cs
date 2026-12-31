namespace GalgameManager.Helpers;

public sealed class DailyPlayRecord
{
    public DateTime Date { get; init; }
    public int Minutes { get; init; }
}

public sealed class Recent14DayPoint
{
    public DateTime Date { get; init; }
    public int Minutes { get; init; }
    public bool IsAboveAverage { get; init; }
}

public sealed class HeatmapCell
{
    public DateTime Date { get; init; }
    public int Minutes { get; init; }
    public int Level { get; init; }
    public int WeekColumn { get; init; }
    public int WeekRow { get; init; }
}

public sealed class HeatmapYearData
{
    public int Year { get; init; }
    public IReadOnlyList<HeatmapCell> Cells { get; init; } = [];
    public int PlayDays { get; init; }
    public int TotalMinutes { get; init; }
    public int LongestStreakDays { get; init; }
    public DateTime? LongestStreakStart { get; init; }
    public DateTime? LongestStreakEnd { get; init; }
    public DailyPlayRecord? PeakDay { get; init; }
    public int WeekCount { get; init; }
    public int FirstDayOffset { get; init; }
}

public sealed class CumulativeComparisonData
{
    public int CurrentYear { get; init; }
    public int PreviousYear { get; init; }
    public IReadOnlyList<double> CurrentCumulativeMinutes { get; init; } = [];
    public IReadOnlyList<double> PreviousCumulativeMinutes { get; init; } = [];
    public double CurrentTotalMinutes { get; init; }
    public double PreviousSamePeriodMinutes { get; init; }
    public double DifferenceMinutes { get; init; }
    public int DayCount { get; init; }
}

public sealed class GameInsightsResult
{
    public bool HasRecords { get; init; }
    public int TotalMinutes { get; init; }
    public int ValidPlayDays { get; init; }
    public double AveragePerValidDayMinutes { get; init; }
    public DateTime? FirstPlayDate { get; init; }
    public DateTime? LastPlayDate { get; init; }
    public DailyPlayRecord? BusiestDay { get; init; }
    public int LongestStreakDays { get; init; }
    public DateTime? LongestStreakStart { get; init; }
    public DateTime? LongestStreakEnd { get; init; }
    public int LongestGapDays { get; init; }
    public DateTime? LongestGapStart { get; init; }
    public DateTime? LongestGapEnd { get; init; }
    public int Recent30DayMinutes { get; init; }
    public int Previous30DayMinutes { get; init; }
    public double? ChangePercent { get; init; }
    public int LibraryRank { get; init; }
    public int LibraryTotalWithRecords { get; init; }
    public int LibraryTotalMinutes { get; init; }
    public double? LibrarySharePercent { get; init; }
    public IReadOnlyList<Recent14DayPoint> Recent14Days { get; init; } = [];
    public int DaysAboveAverage14 { get; init; }
    public int DaysBelowAverage14 { get; init; }
    public DailyPlayRecord? PeakDay14 { get; init; }
    public HeatmapYearData Heatmap { get; init; } = new();
    public IReadOnlyList<int> AvailableYears { get; init; } = [];
    public CumulativeComparisonData Cumulative { get; init; } = new();
}

/// <summary>
/// 游戏详情页数据洞察聚合（纯托管，零 WinRT / DI 依赖）。所有"今天"都由调用方注入，保证测试确定性。
/// </summary>
public static class GameInsightsHelper
{
    public const int RecentWindowDays = 30;
    public const int Recent14DayWindow = 14;

    public static GameInsightsResult Compute(
        IReadOnlyDictionary<string, int>? playedTime,
        DateTime today,
        IEnumerable<IReadOnlyDictionary<string, int>?>? libraryPlayedTimes = null,
        int? heatmapYear = null)
    {
        Dictionary<DateTime, int> daily = Normalize(playedTime);
        DateTime todayDate = today.Date;
        List<KeyValuePair<DateTime, int>> sorted = daily.OrderBy(pair => pair.Key).ToList();

        int totalMinutes = 0;
        int longestStreakDays = 0;
        DateTime? longestStreakStart = null;
        DateTime? longestStreakEnd = null;
        DailyPlayRecord? busiestDay = null;
        int currentStreak = 0;
        DateTime currentStreakStart = default;

        for (int i = 0; i < sorted.Count; i++)
        {
            (DateTime date, int minutes) = sorted[i];
            totalMinutes += minutes;

            if (busiestDay is null || minutes > busiestDay.Minutes)
                busiestDay = new DailyPlayRecord { Date = date, Minutes = minutes };

            if (i > 0 && sorted[i - 1].Key.AddDays(1) == date)
            {
                currentStreak++;
            }
            else
            {
                currentStreak = 1;
                currentStreakStart = date;
            }

            if (currentStreak > longestStreakDays)
            {
                longestStreakDays = currentStreak;
                longestStreakStart = currentStreakStart;
                longestStreakEnd = date;
            }
        }

        int longestGapDays = 0;
        DateTime? longestGapStart = null;
        DateTime? longestGapEnd = null;
        for (int i = 1; i < sorted.Count; i++)
        {
            int gapDays = (sorted[i].Key - sorted[i - 1].Key).Days - 1;
            if (gapDays > longestGapDays)
            {
                longestGapDays = gapDays;
                longestGapStart = sorted[i - 1].Key;
                longestGapEnd = sorted[i].Key;
            }
        }

        int validPlayDays = sorted.Count;
        bool hasRecords = validPlayDays > 0;
        double averagePerValidDay = hasRecords ? totalMinutes / (double)validPlayDays : 0;

        DateTime recent30Start = todayDate.AddDays(-(RecentWindowDays - 1));
        DateTime previous30End = recent30Start.AddDays(-1);
        DateTime previous30Start = previous30End.AddDays(-(RecentWindowDays - 1));
        int recent30Minutes = 0;
        int previous30Minutes = 0;
        foreach ((DateTime date, int minutes) in sorted)
        {
            if (date >= recent30Start && date <= todayDate)
                recent30Minutes += minutes;
            else if (date >= previous30Start && date <= previous30End)
                previous30Minutes += minutes;
        }
        double? changePercent = previous30Minutes > 0
            ? (recent30Minutes - previous30Minutes) * 100.0 / previous30Minutes
            : null;

        List<Recent14DayPoint> recent14 = [];
        int daysAboveAverage = 0;
        int daysBelowAverage = 0;
        DailyPlayRecord? peakDay14 = null;
        DateTime recent14Start = todayDate.AddDays(-(Recent14DayWindow - 1));
        for (int i = 0; i < Recent14DayWindow; i++)
        {
            DateTime date = recent14Start.AddDays(i);
            int minutes = daily.GetValueOrDefault(date);
            bool above = averagePerValidDay > 0 && minutes > averagePerValidDay;
            if (above) daysAboveAverage++;
            else if (averagePerValidDay > 0 && minutes > 0 && minutes < averagePerValidDay) daysBelowAverage++;
            recent14.Add(new Recent14DayPoint { Date = date, Minutes = minutes, IsAboveAverage = above });
            if (minutes > 0 && (peakDay14 is null || minutes > peakDay14.Minutes))
                peakDay14 = new DailyPlayRecord { Date = date, Minutes = minutes };
        }

        int libraryRank = 0;
        int libraryTotalWithRecords = 0;
        int libraryTotalMinutes = 0;
        double? librarySharePercent = null;
        if (libraryPlayedTimes is not null)
        {
            List<int> libraryTotals = [];
            foreach (IReadOnlyDictionary<string, int>? libraryGame in libraryPlayedTimes)
            {
                Dictionary<DateTime, int> libraryDaily = Normalize(libraryGame);
                int libraryGameTotal = libraryDaily.Values.Sum();
                if (libraryGameTotal > 0)
                {
                    libraryTotals.Add(libraryGameTotal);
                    libraryTotalMinutes += libraryGameTotal;
                }
            }
            libraryTotalWithRecords = libraryTotals.Count;
            if (totalMinutes > 0 && libraryTotalWithRecords > 0)
            {
                libraryRank = 1 + libraryTotals.Count(value => value > totalMinutes);
                librarySharePercent = libraryTotalMinutes > 0
                    ? totalMinutes * 100.0 / libraryTotalMinutes
                    : null;
            }
        }

        int selectedYear = heatmapYear ?? todayDate.Year;
        HeatmapYearData heatmap = BuildHeatmap(daily, selectedYear);

        SortedSet<int> yearSet = [todayDate.Year, selectedYear];
        foreach (DateTime date in daily.Keys)
            yearSet.Add(date.Year);
        List<int> availableYears = yearSet.OrderByDescending(year => year).ToList();

        CumulativeComparisonData cumulative = BuildCumulative(daily, todayDate);

        return new GameInsightsResult
        {
            HasRecords = hasRecords,
            TotalMinutes = totalMinutes,
            ValidPlayDays = validPlayDays,
            AveragePerValidDayMinutes = averagePerValidDay,
            FirstPlayDate = hasRecords ? sorted[0].Key : null,
            LastPlayDate = hasRecords ? sorted[^1].Key : null,
            BusiestDay = busiestDay,
            LongestStreakDays = longestStreakDays,
            LongestStreakStart = longestStreakStart,
            LongestStreakEnd = longestStreakEnd,
            LongestGapDays = longestGapDays,
            LongestGapStart = longestGapStart,
            LongestGapEnd = longestGapEnd,
            Recent30DayMinutes = recent30Minutes,
            Previous30DayMinutes = previous30Minutes,
            ChangePercent = changePercent,
            LibraryRank = libraryRank,
            LibraryTotalWithRecords = libraryTotalWithRecords,
            LibraryTotalMinutes = libraryTotalMinutes,
            LibrarySharePercent = librarySharePercent,
            Recent14Days = recent14,
            DaysAboveAverage14 = daysAboveAverage,
            DaysBelowAverage14 = daysBelowAverage,
            PeakDay14 = peakDay14,
            Heatmap = heatmap,
            AvailableYears = availableYears,
            Cumulative = cumulative,
        };
    }

    public static HeatmapYearData BuildHeatmap(IReadOnlyDictionary<string, int>? playedTime, int year) =>
        BuildHeatmap(Normalize(playedTime), year);

    /// <summary>0..4 档强度：按本游戏当年峰值相对分档，无记录为 0。</summary>
    public static int ComputeHeatmapLevel(int minutes, int maxMinutes)
    {
        if (minutes <= 0 || maxMinutes <= 0) return 0;
        double ratio = minutes / (double)maxMinutes;
        if (ratio <= 0.25) return 1;
        if (ratio <= 0.5) return 2;
        if (ratio <= 0.75) return 3;
        return 4;
    }

    private static HeatmapYearData BuildHeatmap(Dictionary<DateTime, int> daily, int year)
    {
        DateTime jan1 = new(year, 1, 1);
        int daysInYear = DateTime.IsLeapYear(year) ? 366 : 365;
        int firstDayOffset = ((int)jan1.DayOfWeek + 6) % 7; // 周一为 0
        int weekCount = (firstDayOffset + daysInYear + 6) / 7;
        int maxMinutes = 0;
        for (int i = 0; i < daysInYear; i++)
        {
            int minutes = daily.GetValueOrDefault(jan1.AddDays(i));
            if (minutes > maxMinutes) maxMinutes = minutes;
        }

        List<HeatmapCell> cells = new(daysInYear);
        int playDays = 0;
        int totalMinutes = 0;
        DailyPlayRecord? peakDay = null;
        int longestStreak = 0;
        DateTime? longestStreakStart = null;
        DateTime? longestStreakEnd = null;
        int currentStreak = 0;
        DateTime currentStreakStart = default;

        for (int i = 0; i < daysInYear; i++)
        {
            DateTime date = jan1.AddDays(i);
            int minutes = daily.GetValueOrDefault(date);
            int weekColumn = (firstDayOffset + i) / 7;
            int weekRow = ((int)date.DayOfWeek + 6) % 7;
            cells.Add(new HeatmapCell
            {
                Date = date,
                Minutes = minutes,
                Level = ComputeHeatmapLevel(minutes, maxMinutes),
                WeekColumn = weekColumn,
                WeekRow = weekRow,
            });

            if (minutes <= 0) continue;
            playDays++;
            totalMinutes += minutes;
            if (peakDay is null || minutes > peakDay.Minutes)
                peakDay = new DailyPlayRecord { Date = date, Minutes = minutes };
            if (i > 0 && daily.GetValueOrDefault(date.AddDays(-1)) > 0)
            {
                currentStreak++;
            }
            else
            {
                currentStreak = 1;
                currentStreakStart = date;
            }
            if (currentStreak > longestStreak)
            {
                longestStreak = currentStreak;
                longestStreakStart = currentStreakStart;
                longestStreakEnd = date;
            }
        }

        return new HeatmapYearData
        {
            Year = year,
            Cells = cells,
            PlayDays = playDays,
            TotalMinutes = totalMinutes,
            LongestStreakDays = longestStreak,
            LongestStreakStart = longestStreakStart,
            LongestStreakEnd = longestStreakEnd,
            PeakDay = peakDay,
            WeekCount = weekCount,
            FirstDayOffset = firstDayOffset,
        };
    }

    private static CumulativeComparisonData BuildCumulative(Dictionary<DateTime, int> daily, DateTime today)
    {
        int currentYear = today.Year;
        int previousYear = currentYear - 1;
        int dayCount = Math.Max(1, today.DayOfYear);
        DateTime currentStart = new(currentYear, 1, 1);
        DateTime previousStart = new(previousYear, 1, 1);
        int previousDaysInYear = DateTime.IsLeapYear(previousYear) ? 366 : 365;

        double[] current = new double[dayCount];
        double[] previous = new double[dayCount];
        double currentRunning = 0;
        double previousRunning = 0;
        for (int i = 0; i < dayCount; i++)
        {
            DateTime currentDate = currentStart.AddDays(i);
            if (currentDate <= today)
                currentRunning += daily.GetValueOrDefault(currentDate);
            current[i] = currentRunning;

            if (i < previousDaysInYear)
                previousRunning += daily.GetValueOrDefault(previousStart.AddDays(i));
            previous[i] = previousRunning;
        }

        double currentTotal = current[^1];
        double previousTotal = previous[^1];
        return new CumulativeComparisonData
        {
            CurrentYear = currentYear,
            PreviousYear = previousYear,
            CurrentCumulativeMinutes = current,
            PreviousCumulativeMinutes = previous,
            CurrentTotalMinutes = currentTotal,
            PreviousSamePeriodMinutes = previousTotal,
            DifferenceMinutes = currentTotal - previousTotal,
            DayCount = dayCount,
        };
    }

    public static Dictionary<DateTime, int> Normalize(IReadOnlyDictionary<string, int>? playedTime)
    {
        Dictionary<DateTime, int> daily = [];
        if (playedTime is null) return daily;
        foreach (KeyValuePair<string, int> pair in playedTime)
        {
            if (pair.Value <= 0 || string.IsNullOrWhiteSpace(pair.Key)) continue;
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
        return daily;
    }
}
