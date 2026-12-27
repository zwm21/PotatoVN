using GalgameManager.Contracts.Services;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Sources;

namespace GalgameManager.Services;

public sealed class AnnualReportSnapshotService(
    IGalgameCollectionService gameService,
    ICategoryService categoryService,
    TimeProvider timeProvider)
{
    public AnnualReportSnapshot Capture()
    {
        DateTime now = timeProvider.GetLocalNow().DateTime;
        HashSet<Category> developerCategories = [.. categoryService.DeveloperGroup?.Categories ?? []];
        HashSet<Category>? engineCategories = categoryService.EngineGroup is { } engineGroup
            ? [.. engineGroup.Categories]
            : null;
        List<ReportGameSnapshot> games = [];
        var invalidDateRecords = 0;
        var nonPositiveRecords = 0;
        var mergedDateRecords = 0;
        var unknownAddedDateGames = 0;
        var gamesWithoutTags = 0;
        var gamesWithoutDevelopers = 0;
        var gamesWithoutEngine = 0;
        var gamesWithoutSources = 0;

        foreach (Galgame game in gameService.Galgames)
        {
            Dictionary<DateOnly, long> playDays = new();
            foreach (KeyValuePair<string, int> record in game.PlayedTime)
            {
                if (record.Value <= 0)
                {
                    nonPositiveRecords++;
                    continue;
                }

                DateTime date = Utils.TryParseDateGuessCulture(record.Key);
                if (date == DateTime.MinValue)
                {
                    invalidDateRecords++;
                    continue;
                }

                DateOnly day = DateOnly.FromDateTime(date);
                if (playDays.ContainsKey(day))
                    mergedDateRecords++;
                playDays[day] = playDays.GetValueOrDefault(day) + record.Value;
            }

            List<string> tags = NormalizeNames(game.Tags.Value ?? []);
            if (tags.Count == 0)
                gamesWithoutTags++;

            HashSet<string> developers = new(StringComparer.OrdinalIgnoreCase);
            foreach (string name in DeveloperParser.Parse(game.Developer.Value))
            {
                string? normalized = NormalizeName(name);
                if (normalized is not null)
                    developers.Add(normalized);
            }

            if (developers.Count == 0)
            {
                foreach (Category category in game.Categories)
                {
                    if (developerCategories.Contains(category))
                        developers.Add(category.Name);
                }
            }

            List<string> developerNames = developers
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (developerNames.Count == 0)
                gamesWithoutDevelopers++;

            Category? engineCategory = engineCategories is not null
                ? FindFirstCategoryInSet(game.Categories, engineCategories)
                : categoryService.GetEngineCategory(game);
            string? engine = NormalizeName(engineCategory?.Name)
                ?? NormalizeName(game.Engine.Value);
            if (engine is null)
                gamesWithoutEngine++;

            List<ReportSourceSnapshot> sources = [];
            foreach (GalgameAndPath entry in game.SourceEntries)
            {
                sources.Add(new ReportSourceSnapshot(
                    entry.EntryId,
                    entry.Source?.Id ?? Guid.Empty,
                    entry.Source?.Name ?? string.Empty,
                    entry.Source?.SourceType ?? GalgameSourceType.UnKnown,
                    entry.Path,
                    entry.IsLocalInstallation,
                    entry.IsPreferred));
            }

            if (sources.Count == 0)
                gamesWithoutSources++;

            DateOnly? addedDate = game.AddTime == DateTime.MinValue
                ? null
                : DateOnly.FromDateTime(game.AddTime);
            if (addedDate is null)
                unknownAddedDateGames++;

            games.Add(new ReportGameSnapshot(
                game.Uuid,
                game.Name.Value ?? string.Empty,
                game.ImagePath.Value,
                addedDate,
                game.PlayType,
                game.MyRate,
                tags,
                developerNames,
                engine,
                sources,
                playDays
                    .OrderBy(pair => pair.Key)
                    .Select(pair => new ReportPlayDaySnapshot(pair.Key, pair.Value))
                    .ToList()));
        }

        return new AnnualReportSnapshot(
            now,
            DateOnly.FromDateTime(now),
            games,
            new ReportDataQuality(
                invalidDateRecords,
                nonPositiveRecords,
                mergedDateRecords,
                unknownAddedDateGames,
                gamesWithoutTags,
                gamesWithoutDevelopers,
                gamesWithoutEngine,
                gamesWithoutSources));
    }

    private static Category? FindFirstCategoryInSet(IEnumerable<Category> categories, HashSet<Category> set)
    {
        foreach (Category category in categories)
            if (set.Contains(category))
                return category;
        return null;
    }

    private static List<string> NormalizeNames(IEnumerable<string> names)
    {
        HashSet<string> normalized = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            string? value = NormalizeName(name);
            if (value is not null)
                normalized.Add(value);
        }

        return normalized.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        string trimmed = name.Trim();
        return trimmed.Length == 0 || trimmed == Galgame.DefaultString ? null : trimmed;
    }
}
