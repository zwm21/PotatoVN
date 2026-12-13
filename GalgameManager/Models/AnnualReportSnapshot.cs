using GalgameManager.Enums;
using GalgameManager.Models.Sources;

namespace GalgameManager.Models;

public sealed record AnnualReportSnapshot(
    DateTime CapturedAt,
    DateOnly Today,
    IReadOnlyList<ReportGameSnapshot> Games,
    ReportDataQuality Quality);

public sealed record ReportGameSnapshot(
    Guid Id,
    string Name,
    string? CoverPath,
    DateOnly? AddedDate,
    PlayType Status,
    int Rating,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Developers,
    string? Engine,
    IReadOnlyList<ReportSourceSnapshot> Sources,
    IReadOnlyList<ReportPlayDaySnapshot> PlayDays);

public sealed record ReportPlayDaySnapshot(DateOnly Date, long Minutes);

public sealed record ReportSourceSnapshot(
    Guid EntryId,
    Guid SourceId,
    string SourceName,
    GalgameSourceType SourceType,
    string Path,
    bool IsLocal,
    bool IsPreferred);

public sealed record ReportDataQuality(
    int InvalidDateRecords,
    int NonPositiveRecords,
    int MergedDateRecords,
    int UnknownAddedDateGames,
    int GamesWithoutTags,
    int GamesWithoutDevelopers,
    int GamesWithoutEngine,
    int GamesWithoutSources);
