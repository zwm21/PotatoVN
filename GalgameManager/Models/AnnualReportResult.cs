using GalgameManager.Enums;
using GalgameManager.Models.Sources;

namespace GalgameManager.Models;

public enum AnnualReportRangeKind
{
    Year,
    LastYear,
    All
}

public sealed record AnnualReportRange(AnnualReportRangeKind Kind, int? Year = null)
{
    public static AnnualReportRange LastYear { get; } = new(AnnualReportRangeKind.LastYear);
    public static AnnualReportRange All { get; } = new(AnnualReportRangeKind.All);
    public static AnnualReportRange ForYear(int year) => new(AnnualReportRangeKind.Year, year);
}

public sealed record AnnualReportResult(
    int Year,
    DateOnly Today,
    AnnualReportOverview Overview,
    AnnualReportRhythm Rhythm,
    AnnualReportWorks Works,
    AnnualReportTaste Taste,
    AnnualReportProduction Production,
    AnnualReportCollection Collection,
    AnnualReportEvaluation Evaluation,
    ReportDataQuality Quality,
    AnnualReportRange? Range = null);

public sealed record AnnualReportOverview(
    long TotalMinutes,
    int PlayedGameCount,
    int ActiveDayCount,
    int ActiveMonthCount,
    ReportGameStat? TopGame,
    double TopGameSharePercent)
{
    public bool HasData => PlayedGameCount > 0;
    public bool ShowTopGame => PlayedGameCount >= 3 && TopGame is not null;
}

public sealed record AnnualReportRhythm(
    IReadOnlyList<ReportMonthStat> Months,
    IReadOnlyList<ReportQuarterStat> Quarters,
    bool ShowInsights);

public sealed record ReportMonthStat(
    int Month,
    long Minutes,
    int GameCount,
    ReportGameStat? TopGame);

public sealed record ReportQuarterStat(int Quarter, long Minutes, int GameCount);

public sealed record AnnualReportWorks(
    IReadOnlyList<ReportGameStat> Games,
    IReadOnlyList<ReportDurationBucketStat> DurationBuckets,
    bool ShowRanking,
    double? TopThreeSharePercent);

public enum ReportDurationBucket
{
    UnderTwoHours,
    TwoToTenHours,
    TenToThirtyHours,
    ThirtyPlusHours
}

public sealed record ReportDurationBucketStat(ReportDurationBucket Bucket, int GameCount);

public sealed record ReportGameStat(
    Guid GameId,
    string Name,
    string? CoverPath,
    long Minutes,
    DateOnly FirstPlayDate,
    DateOnly LastPlayDate,
    int ActiveDayCount,
    PlayType Status,
    int Rating,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Developers,
    string? Engine,
    IReadOnlyList<ReportSourceSnapshot> Sources,
    IReadOnlyList<ReportPlayDaySnapshot> PlayDays);

public sealed record AnnualReportTaste(
    IReadOnlyList<ReportTagStat> Tags,
    IReadOnlyList<ReportTagPairStat> TagPairs,
    int UntaggedGameCount,
    bool HasData);

public sealed record ReportTagStat(
    string Name,
    int GameCount,
    long Minutes,
    IReadOnlyList<Guid> GameIds);

public sealed record ReportTagPairStat(string TagA, string TagB, int GameCount);

public sealed record AnnualReportProduction(
    IReadOnlyList<ReportProductionStat> Developers,
    IReadOnlyList<ReportProductionStat> Engines,
    int UnknownDeveloperGameCount,
    int UnknownEngineGameCount);

public sealed record ReportProductionStat(
    string Name,
    int GameCount,
    long Minutes,
    IReadOnlyList<Guid> GameIds);

public sealed record AnnualReportCollection(
    int CurrentLibraryCount,
    int AddedInYearCount,
    int UnknownAddedDateCount,
    int MultiSourceGameCount,
    int GamesWithoutSourceCount,
    IReadOnlyList<ReportSourceTypeStat> SourceTypes);

public sealed record ReportSourceTypeStat(
    GalgameSourceType SourceType,
    int GameCount,
    int EntryCount);

public sealed record AnnualReportEvaluation(
    IReadOnlyList<ReportRatingStat> Ratings,
    IReadOnlyList<ReportStatusStat> Statuses,
    IReadOnlyList<ReportGameStat> RatedGames,
    int RatedGameCount,
    double? AverageRating,
    double RatingCoveragePercent,
    bool ShowAverage);

public sealed record ReportRatingStat(int Rating, int GameCount);

public sealed record ReportStatusStat(PlayType Status, int GameCount);
