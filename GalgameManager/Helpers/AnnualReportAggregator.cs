using System.Text.RegularExpressions;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.Sources;

namespace GalgameManager.Helpers;

public static class AnnualReportAggregator
{
    private static readonly HashSet<string> BannedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "PC", "汉化", "GAL", "galgame", "ADV", "R18", "AVG", "游戏", "生肉", "硬盘已存"
    };

    private static readonly Regex YearLikeTagPattern = new(@"(19|20)\d{2}(-\d{1,2})?", RegexOptions.Compiled);

    public static IReadOnlyList<int> GetAvailableYears(AnnualReportSnapshot snapshot)
    {
        HashSet<int> years = [];
        foreach (ReportGameSnapshot game in snapshot.Games)
        {
            foreach (ReportPlayDaySnapshot day in game.PlayDays)
            {
                if (day.Minutes > 0)
                    years.Add(day.Date.Year);
            }
        }

        return years.OrderByDescending(year => year).ToList();
    }

    public static int ResolveYear(AnnualReportSnapshot snapshot)
    {
        IReadOnlyList<int> years = GetAvailableYears(snapshot);
        return years.Contains(snapshot.Today.Year) ? snapshot.Today.Year : (years.Count > 0 ? years[0] : snapshot.Today.Year);
    }

    public static AnnualReportResult Build(
        AnnualReportSnapshot snapshot,
        int year,
        CancellationToken cancellationToken = default) =>
        Build(snapshot, AnnualReportRange.ForYear(year), cancellationToken);

    public static AnnualReportResult Build(
        AnnualReportSnapshot snapshot,
        AnnualReportRange range,
        CancellationToken cancellationToken = default)
    {
        List<YearGame> yearGames = BuildYearGames(snapshot, range, cancellationToken);
        return new AnnualReportResult(
            range.Year ?? snapshot.Today.Year,
            snapshot.Today,
            BuildOverview(yearGames),
            BuildRhythm(yearGames, cancellationToken),
            BuildWorks(yearGames),
            BuildTaste(yearGames, cancellationToken),
            BuildProduction(yearGames, cancellationToken),
            BuildCollection(snapshot, range),
            BuildEvaluation(yearGames),
            snapshot.Quality,
            range);
    }

    private static List<YearGame> BuildYearGames(
        AnnualReportSnapshot snapshot,
        AnnualReportRange range,
        CancellationToken cancellationToken)
    {
        DateOnly today = snapshot.Today;
        DateOnly lastYearStart = today.AddDays(-364);
        List<YearGame> result = [];
        foreach (ReportGameSnapshot game in snapshot.Games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<ReportPlayDaySnapshot> days = game.PlayDays
                .Where(day => day.Minutes > 0 && IsDayInRange(day.Date, range, today, lastYearStart))
                .GroupBy(day => day.Date)
                .Select(group => new ReportPlayDaySnapshot(group.Key, group.Sum(day => day.Minutes)))
                .OrderBy(day => day.Date)
                .ToList();
            if (days.Count == 0)
                continue;

            result.Add(new YearGame(game, days, days.Sum(day => day.Minutes)));
        }

        return result;
    }

    private static bool IsDayInRange(DateOnly date, AnnualReportRange range, DateOnly today, DateOnly lastYearStart)
    {
        return range.Kind switch
        {
            AnnualReportRangeKind.Year => date.Year == (range.Year ?? today.Year),
            AnnualReportRangeKind.LastYear => date >= lastYearStart && date <= today,
            _ => true
        };
    }

    private static AnnualReportOverview BuildOverview(List<YearGame> games)
    {
        long totalMinutes = games.Sum(game => game.Minutes);
        HashSet<DateOnly> activeDays = games.SelectMany(game => game.Days).Select(day => day.Date).ToHashSet();
        HashSet<(int Year, int Month)> activeMonths = games
            .SelectMany(game => game.Days)
            .Select(day => (day.Date.Year, day.Date.Month))
            .ToHashSet();
        YearGame? topGame = games
            .OrderByDescending(game => game.Minutes)
            .ThenBy(game => game.Game.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(game => game.Game.Id)
            .FirstOrDefault();

        double topGameSharePercent = topGame is not null && totalMinutes > 0
            ? (double)topGame.Minutes / totalMinutes * 100
            : 0;

        return new AnnualReportOverview(
            totalMinutes,
            games.Count,
            activeDays.Count,
            activeMonths.Count,
            topGame is null ? null : BuildGameStat(topGame),
            topGameSharePercent);
    }

    private static AnnualReportRhythm BuildRhythm(
        List<YearGame> games,
        CancellationToken cancellationToken)
    {
        long[] monthlyMinutes = new long[12];
        HashSet<Guid>[] monthlyGames = Enumerable.Range(0, 12).Select(_ => new HashSet<Guid>()).ToArray();
        Dictionary<int, Dictionary<Guid, long>> monthlyGameMinutes = new();

        foreach (YearGame game in games)
        {
            foreach (ReportPlayDaySnapshot day in game.Days)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int monthIndex = day.Date.Month - 1;
                monthlyMinutes[monthIndex] += day.Minutes;
                monthlyGames[monthIndex].Add(game.Game.Id);
                if (!monthlyGameMinutes.TryGetValue(monthIndex, out Dictionary<Guid, long>? gameMinutes))
                {
                    gameMinutes = new Dictionary<Guid, long>();
                    monthlyGameMinutes[monthIndex] = gameMinutes;
                }

                gameMinutes[game.Game.Id] = gameMinutes.GetValueOrDefault(game.Game.Id) + day.Minutes;
            }
        }

        List<ReportMonthStat> months = [];
        Dictionary<Guid, YearGame> gamesById = new(games.Count);
        foreach (YearGame game in games)
            gamesById.TryAdd(game.Game.Id, game);
        for (var monthIndex = 0; monthIndex < 12; monthIndex++)
        {
            YearGame? topGame = null;
            if (monthlyGameMinutes.TryGetValue(monthIndex, out Dictionary<Guid, long>? gameMinutes))
            {
                Guid topGameId = gameMinutes
                    .OrderByDescending(pair => pair.Value)
                    .ThenBy(pair => gamesById[pair.Key].Game.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(pair => pair.Key)
                    .First().Key;
                topGame = gamesById[topGameId];
            }

            months.Add(new ReportMonthStat(
                monthIndex + 1,
                monthlyMinutes[monthIndex],
                monthlyGames[monthIndex].Count,
                topGame is null ? null : BuildGameStat(topGame)));
        }

        List<ReportQuarterStat> quarters = [];
        for (var quarter = 0; quarter < 4; quarter++)
        {
            int start = quarter * 3;
            quarters.Add(new ReportQuarterStat(
                quarter + 1,
                monthlyMinutes.Skip(start).Take(3).Sum(),
                monthlyGames.Skip(start).Take(3).SelectMany(ids => ids).Distinct().Count()));
        }

        int activeMonthCount = months.Count(month => month.Minutes > 0);
        return new AnnualReportRhythm(months, quarters, activeMonthCount >= 3);
    }

    private static AnnualReportWorks BuildWorks(List<YearGame> games)
    {
        List<ReportGameStat> gameStats = games
            .OrderByDescending(game => game.Minutes)
            .ThenBy(game => game.Game.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(game => game.Game.Id)
            .Select(BuildGameStat)
            .ToList();

        Dictionary<ReportDurationBucket, int> buckets = Enum.GetValues<ReportDurationBucket>()
            .ToDictionary(bucket => bucket, _ => 0);
        foreach (YearGame game in games)
        {
            ReportDurationBucket bucket = game.Minutes switch
            {
                < 120 => ReportDurationBucket.UnderTwoHours,
                < 600 => ReportDurationBucket.TwoToTenHours,
                < 1800 => ReportDurationBucket.TenToThirtyHours,
                _ => ReportDurationBucket.ThirtyPlusHours
            };
            buckets[bucket]++;
        }

        long totalMinutes = games.Sum(game => game.Minutes);
        double? topThreeSharePercent = games.Count >= 3 && totalMinutes > 0
            ? (double)games.OrderByDescending(game => game.Minutes).Take(3).Sum(game => game.Minutes) / totalMinutes * 100
            : null;

        return new AnnualReportWorks(
            gameStats,
            Enum.GetValues<ReportDurationBucket>()
                .Select(bucket => new ReportDurationBucketStat(bucket, buckets[bucket]))
                .ToList(),
            games.Count >= 3,
            topThreeSharePercent);
    }

    private static AnnualReportTaste BuildTaste(
        List<YearGame> games,
        CancellationToken cancellationToken)
    {
        Dictionary<string, TagAccumulator> tags = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<(string KeyA, string KeyB), TagPairAccumulator> pairs = [];
        var untaggedGameCount = 0;

        foreach (YearGame game in games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<string> gameTags = game.Game.Tags
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(tag => !BannedTags.Contains(tag) && !YearLikeTagPattern.IsMatch(tag))
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (gameTags.Count == 0)
            {
                untaggedGameCount++;
                continue;
            }

            foreach (string tag in gameTags)
            {
                if (!tags.TryGetValue(tag, out TagAccumulator? accumulator))
                {
                    accumulator = new TagAccumulator(tag);
                    tags.Add(tag, accumulator);
                }

                accumulator.GameIds.Add(game.Game.Id);
                accumulator.Minutes += game.Minutes;
            }

            for (var left = 0; left < gameTags.Count; left++)
            {
                for (var right = left + 1; right < gameTags.Count; right++)
                {
                    string tagA = gameTags[left];
                    string tagB = gameTags[right];
                    (string Key, string Display) first = ToPairPart(tagA);
                    (string Key, string Display) second = ToPairPart(tagB);
                    if (string.CompareOrdinal(first.Key, second.Key) > 0)
                        (first, second) = (second, first);

                    var key = (first.Key, second.Key);
                    if (!pairs.TryGetValue(key, out TagPairAccumulator? accumulator))
                    {
                        accumulator = new TagPairAccumulator(first.Display, second.Display);
                        pairs.Add(key, accumulator);
                    }

                    accumulator.GameIds.Add(game.Game.Id);
                }
            }
        }

        List<ReportTagStat> tagStats = tags.Values
            .OrderByDescending(tag => tag.GameIds.Count)
            .ThenByDescending(tag => tag.Minutes)
            .ThenBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
            .Select(tag => new ReportTagStat(tag.Name, tag.GameIds.Count, tag.Minutes, tag.GameIds.ToList()))
            .ToList();

        List<ReportTagPairStat> pairStats = pairs.Values
            .OrderByDescending(pair => pair.GameIds.Count)
            .ThenBy(pair => pair.TagA, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.TagB, StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .Select(pair => new ReportTagPairStat(pair.TagA, pair.TagB, pair.GameIds.Count))
            .ToList();

        return new AnnualReportTaste(tagStats, pairStats, untaggedGameCount, games.Count > 0);
    }

    private static AnnualReportProduction BuildProduction(
        List<YearGame> games,
        CancellationToken cancellationToken)
    {
        Dictionary<string, ProductionAccumulator> developers = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, ProductionAccumulator> engines = new(StringComparer.OrdinalIgnoreCase);
        var unknownDeveloperGameCount = 0;
        var unknownEngineGameCount = 0;

        foreach (YearGame game in games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<string> gameDevelopers = game.Game.Developers
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (gameDevelopers.Count == 0)
                unknownDeveloperGameCount++;
            else
            {
                foreach (string developer in gameDevelopers)
                    AddProduction(developers, developer, game);
            }

            if (string.IsNullOrWhiteSpace(game.Game.Engine))
                unknownEngineGameCount++;
            else
                AddProduction(engines, game.Game.Engine, game);
        }

        return new AnnualReportProduction(
            BuildProductionStats(developers),
            BuildProductionStats(engines),
            unknownDeveloperGameCount,
            unknownEngineGameCount);
    }

    private static AnnualReportCollection BuildCollection(AnnualReportSnapshot snapshot, AnnualReportRange range)
    {
        Dictionary<GalgameSourceType, SourceAccumulator> sources = [];
        var multiSourceGameCount = 0;
        var gamesWithoutSourceCount = 0;

        foreach (ReportGameSnapshot game in snapshot.Games)
        {
            if (game.Sources.Count > 1)
                multiSourceGameCount++;
            if (game.Sources.Count == 0)
                gamesWithoutSourceCount++;

            foreach (ReportSourceSnapshot source in game.Sources)
            {
                if (!sources.TryGetValue(source.SourceType, out SourceAccumulator? accumulator))
                {
                    accumulator = new SourceAccumulator();
                    sources.Add(source.SourceType, accumulator);
                }

                accumulator.GameIds.Add(game.Id);
                accumulator.EntryCount++;
            }
        }

        List<ReportSourceTypeStat> sourceStats = sources
            .Select(pair => new ReportSourceTypeStat(pair.Key, pair.Value.GameIds.Count, pair.Value.EntryCount))
            .OrderByDescending(stat => stat.GameCount)
            .ThenBy(stat => stat.SourceType)
            .ToList();

        DateOnly today = snapshot.Today;
        DateOnly lastYearStart = today.AddDays(-364);
        int addedCount = range.Kind switch
        {
            AnnualReportRangeKind.Year => snapshot.Games.Count(game =>
                game.AddedDate?.Year == (range.Year ?? today.Year)),
            AnnualReportRangeKind.LastYear => snapshot.Games.Count(game =>
                game.AddedDate is { } added && added >= lastYearStart && added <= today),
            _ => snapshot.Games.Count(game => game.AddedDate is not null)
        };

        return new AnnualReportCollection(
            snapshot.Games.Count,
            addedCount,
            snapshot.Games.Count(game => game.AddedDate is null),
            multiSourceGameCount,
            gamesWithoutSourceCount,
            sourceStats);
    }

    private static AnnualReportEvaluation BuildEvaluation(List<YearGame> games)
    {
        List<YearGame> ratedGames = games.Where(game => game.Game.Rating > 0).ToList();
        Dictionary<int, int> ratings = ratedGames
            .GroupBy(game => game.Game.Rating)
            .ToDictionary(group => group.Key, group => group.Count());
        double? averageRating = ratedGames.Count >= 3
            ? ratedGames.Average(game => game.Game.Rating)
            : null;
        double ratingCoveragePercent = games.Count > 0
            ? (double)ratedGames.Count / games.Count * 100
            : 0;

        List<ReportStatusStat> statuses = Enum.GetValues<PlayType>()
            .Select(status => new ReportStatusStat(status, games.Count(game => game.Game.Status == status)))
            .Where(stat => stat.GameCount > 0)
            .OrderByDescending(stat => stat.GameCount)
            .ThenBy(stat => stat.Status)
            .ToList();

        List<ReportGameStat> ratedGameStats = ratedGames
            .OrderByDescending(game => game.Game.Rating)
            .ThenByDescending(game => game.Minutes)
            .ThenBy(game => game.Game.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(game => game.Game.Id)
            .Select(BuildGameStat)
            .ToList();

        return new AnnualReportEvaluation(
            ratings
                .OrderBy(pair => pair.Key)
                .Select(pair => new ReportRatingStat(pair.Key, pair.Value))
                .ToList(),
            statuses,
            ratedGameStats,
            ratedGames.Count,
            averageRating,
            ratingCoveragePercent,
            averageRating is not null);
    }

    private static ReportGameStat BuildGameStat(YearGame game)
    {
        return new ReportGameStat(
            game.Game.Id,
            game.Game.Name,
            game.Game.CoverPath,
            game.Minutes,
            game.Days[0].Date,
            game.Days[^1].Date,
            game.Days.Count,
            game.Game.Status,
            game.Game.Rating,
            game.Game.Tags,
            game.Game.Developers,
            game.Game.Engine,
            game.Game.Sources,
            game.Days);
    }

    private static void AddProduction(
        Dictionary<string, ProductionAccumulator> source,
        string name,
        YearGame game)
    {
        if (!source.TryGetValue(name, out ProductionAccumulator? accumulator))
        {
            accumulator = new ProductionAccumulator(name);
            source.Add(name, accumulator);
        }

        accumulator.GameIds.Add(game.Game.Id);
        accumulator.Minutes += game.Minutes;
    }

    private static List<ReportProductionStat> BuildProductionStats(
        Dictionary<string, ProductionAccumulator> source)
    {
        return source.Values
            .OrderByDescending(item => item.GameIds.Count)
            .ThenByDescending(item => item.Minutes)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => new ReportProductionStat(item.Name, item.GameIds.Count, item.Minutes, item.GameIds.ToList()))
            .ToList();
    }

    private static (string Key, string Display) ToPairPart(string tag)
    {
        return (tag.ToUpperInvariant(), tag);
    }

    private sealed record YearGame(ReportGameSnapshot Game, IReadOnlyList<ReportPlayDaySnapshot> Days, long Minutes);

    private sealed class TagAccumulator(string name)
    {
        public string Name { get; } = name;
        public HashSet<Guid> GameIds { get; } = [];
        public long Minutes { get; set; }
    }

    private sealed class TagPairAccumulator(string tagA, string tagB)
    {
        public string TagA { get; } = tagA;
        public string TagB { get; } = tagB;
        public HashSet<Guid> GameIds { get; } = [];
    }

    private sealed class ProductionAccumulator(string name)
    {
        public string Name { get; } = name;
        public HashSet<Guid> GameIds { get; } = [];
        public long Minutes { get; set; }
    }

    private sealed class SourceAccumulator
    {
        public HashSet<Guid> GameIds { get; } = [];
        public int EntryCount { get; set; }
    }
}
