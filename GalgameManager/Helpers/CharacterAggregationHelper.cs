using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public enum CharacterSortKey
{
    RecentGame,
    Name,
    Birthday,
}

public enum CharacterGenderFilter
{
    All,
    Female,
    Male,
    Unknown,
}

public enum BirthdayScope
{
    All,
    Characters,
    Staff,
}

public sealed class CharacterActorSummary
{
    public required string DisplayName { get; init; }
    public Staff? LocalStaff { get; init; }
    public bool IsInLibrary => LocalStaff is not null;
}

public sealed partial class AggregatedCharacterItem : ObservableObject
{
    public required string Key { get; init; }
    public required string WatchKey { get; init; }
    public required GalgameCharacter PrimaryCharacter { get; init; }
    public required Galgame PrimaryGame { get; init; }
    public required IReadOnlyList<(Galgame Game, GalgameCharacter Character)> Appearances { get; init; }
    public required IReadOnlyList<CharacterActorSummary> Actors { get; init; }
    public required string ImagePath { get; init; }
    public required int RelationRank { get; init; }
    public int? BirthYear { get; init; }
    public int? BirthMonth { get; init; }
    public int? BirthDay { get; init; }
    [ObservableProperty] private bool _isWatched;

    public string DisplayName => PrimaryCharacter.Name;
    public string PrimaryGameName => PrimaryGame.Name.Value ?? string.Empty;
    public Gender Gender => PrimaryCharacter.Gender;
    public int AppearanceCount => Appearances.Count;
    public bool HasMultipleAppearances => Appearances.Count > 1;
    public string ExtraAppearancesLabel => Appearances.Count > 1 ? $"+{Appearances.Count - 1}" : string.Empty;
    public bool HasBirthday => BirthMonth is >= 1 and <= 12 && BirthDay is >= 1 and <= 31;
    public string BirthdayLabel => HasBirthday ? $"{BirthMonth}/{BirthDay}" : string.Empty;
    public bool HasActors => Actors.Count > 0;
    public string PrimaryActorName => Actors.Count > 0 ? Actors[0].DisplayName : string.Empty;
    public Staff? PrimaryLocalActor => Actors.FirstOrDefault(a => a.LocalStaff is not null)?.LocalStaff;
    public bool HasLocalActor => PrimaryLocalActor is not null;
    public bool HasOnlyExternalActor => HasActors && !HasLocalActor;

    public string TooltipText
    {
        get
        {
            List<string> lines = [DisplayName];
            if (!string.IsNullOrWhiteSpace(PrimaryGameName))
                lines.Add(HasMultipleAppearances ? $"{PrimaryGameName} (+{Appearances.Count - 1})" : PrimaryGameName);
            if (HasBirthday)
                lines.Add(BirthdayLabel);
            if (HasActors)
                lines.Add(string.Join(", ", Actors.Select(a => a.DisplayName)));
            return string.Join("\n", lines);
        }
    }
}

public sealed partial class BirthdayEntryItem : ObservableObject
{
    public required string WatchKey { get; init; }
    public required string DisplayName { get; init; }
    public required string Subtitle { get; init; }
    public required string ImagePath { get; init; }
    public required int Month { get; init; }
    public required int Day { get; init; }
    public required int DaysUntil { get; init; }
    public required double ProgressPercent { get; init; }
    public required bool IsStaff { get; init; }
    public required string TypeLabel { get; init; }
    public required string CountdownLabel { get; init; }
    public GalgameCharacter? Character { get; init; }
    public Staff? Staff { get; init; }
    [ObservableProperty] private bool _isWatched;

    public bool IsToday => DaysUntil == 0;
    public bool IsNotToday => DaysUntil > 0;
    public string DaysNumberText => DaysUntil.ToString();
    public string DateLabel => $"{Month}/{Day}";
    public string TooltipText =>
        string.IsNullOrWhiteSpace(Subtitle)
            ? $"{DisplayName} ({DateLabel})"
            : $"{DisplayName} ({DateLabel})\n{Subtitle}";
}

public sealed class BirthdayMonthGroup
{
    public required int Month { get; init; }
    public required string Header { get; init; }
    public required bool IsCurrentMonth { get; init; }
    public required ObservableCollection<BirthdayEntryItem> Items { get; init; }
    public int Count => Items.Count;
}

public static partial class CharacterAggregationHelper
{
    [GeneratedRegex(@"^\s*(\d{1,2})\s*(?:月|[-/\.])\s*(\d{1,2})\s*日?\s*$")]
    private static partial Regex MonthDayRegex();

    public static List<AggregatedCharacterItem> BuildAggregatedCharacters(
        IEnumerable<Galgame> games,
        IStaffService? staffService)
    {
        (Dictionary<int, Staff> staffByBgmId, Dictionary<string, Staff> staffByVndbId) = BuildStaffIndex(staffService);

        Dictionary<string, List<(Galgame Game, GalgameCharacter Character)>> groups = new(StringComparer.Ordinal);
        List<string> order = [];

        foreach (Galgame game in games)
        {
            if (game.Characters is null || game.Characters.Count == 0) continue;
            for (int i = 0; i < game.Characters.Count; i++)
            {
                GalgameCharacter character = game.Characters[i];
                if (character is null || string.IsNullOrWhiteSpace(character.Name)) continue;

                string key = BuildCharacterKey(game, character, i);
                if (!groups.TryGetValue(key, out List<(Galgame Game, GalgameCharacter Character)>? list))
                {
                    list = [];
                    groups[key] = list;
                    order.Add(key);
                }
                list.Add((game, character));
            }
        }

        List<AggregatedCharacterItem> result = new(order.Count);
        foreach (string key in order)
        {
            List<(Galgame Game, GalgameCharacter Character)> appearances = groups[key];
            (Galgame Game, GalgameCharacter Character) primary = appearances
                .OrderBy(item => MetadataLinkHelper.GetCharacterRelationRank(item.Character.Relation))
                .ThenByDescending(item => ScoreCompleteness(item.Character))
                .ThenByDescending(item => item.Game.LastPlayTime)
                .First();

            (int? year, int? month, int? day) = ResolveBirthday(appearances.Select(a => a.Character));
            string imagePath = ResolveImagePath(appearances.Select(a => a.Character));
            List<CharacterActorSummary> actors = ResolveActors(
                appearances.Select(a => a.Character),
                staffByBgmId,
                staffByVndbId);

            result.Add(new AggregatedCharacterItem
            {
                Key = key,
                WatchKey = BuildWatchedCharacterKey(key, primary.Game, primary.Character),
                PrimaryCharacter = primary.Character,
                PrimaryGame = primary.Game,
                Appearances = appearances,
                Actors = actors,
                ImagePath = imagePath,
                RelationRank = MetadataLinkHelper.GetCharacterRelationRank(primary.Character.Relation),
                BirthYear = year,
                BirthMonth = month,
                BirthDay = day,
            });
        }

        return result;
    }

    public static List<AggregatedCharacterItem> FilterAndSortCharacters(
        IEnumerable<AggregatedCharacterItem> items,
        string? searchKey,
        CharacterGenderFilter genderFilter,
        bool onlyPrimary,
        bool onlyWithBirthday,
        bool onlyWithActors,
        CharacterSortKey sortKey)
    {
        string query = searchKey?.Trim() ?? string.Empty;
        IEnumerable<AggregatedCharacterItem> filtered = items;

        if (genderFilter != CharacterGenderFilter.All)
        {
            Gender targetGender = genderFilter switch
            {
                CharacterGenderFilter.Female => Gender.Female,
                CharacterGenderFilter.Male => Gender.Male,
                _ => Gender.Unknown,
            };
            filtered = filtered.Where(item => item.Gender == targetGender);
        }

        if (onlyPrimary)
            filtered = filtered.Where(item => item.RelationRank <= 1);
        if (onlyWithBirthday)
            filtered = filtered.Where(item => item.HasBirthday);
        if (onlyWithActors)
            filtered = filtered.Where(item => item.HasActors);

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(item =>
                item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Appearances.Any(a => (a.Game.Name.Value ?? string.Empty)
                    .Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                item.Actors.Any(a => a.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        return sortKey switch
        {
            CharacterSortKey.Name => filtered
                .OrderBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.PrimaryGameName, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            CharacterSortKey.Birthday => filtered
                .OrderByDescending(item => item.HasBirthday)
                .ThenBy(item => item.BirthMonth ?? 99)
                .ThenBy(item => item.BirthDay ?? 99)
                .ThenBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            _ => filtered
                .OrderByDescending(item => item.PrimaryGame.LastPlayTime)
                .ThenBy(item => item.PrimaryGameName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.RelationRank)
                .ThenBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
        };
    }

    public static int? ComputeDaysUntilBirthday(int month, int day, DateTime today)
    {
        if (!IsValidMonthDay(month, day)) return null;
        DateTime baseDate = today.Date;
        DateTime candidate = new(baseDate.Year, month, Math.Min(day, DateTime.DaysInMonth(baseDate.Year, month)));
        if (candidate < baseDate)
            candidate = new(baseDate.Year + 1, month, Math.Min(day, DateTime.DaysInMonth(baseDate.Year + 1, month)));
        return (candidate - baseDate).Days;
    }

    public static double ComputeBirthdayProgressPercent(int month, int day, DateTime today)
    {
        if (!IsValidMonthDay(month, day)) return 0;
        DateTime baseDate = today.Date;
        DateTime next = new(baseDate.Year, month, Math.Min(day, DateTime.DaysInMonth(baseDate.Year, month)));
        if (next == baseDate) return 100;
        DateTime prev;
        if (next < baseDate)
        {
            prev = next;
            next = new(baseDate.Year + 1, month, Math.Min(day, DateTime.DaysInMonth(baseDate.Year + 1, month)));
        }
        else
        {
            prev = new(baseDate.Year - 1, month, Math.Min(day, DateTime.DaysInMonth(baseDate.Year - 1, month)));
        }
        double totalDays = Math.Max(1, (next - prev).TotalDays);
        double elapsed = Math.Clamp((baseDate - prev).TotalDays, 0, totalDays);
        return Math.Round(elapsed / totalDays * 100.0, 1);
    }

    public static string BuildWatchedStaffKey(Staff staff) => $"staff:{staff.Id:N}";

    public static string BuildWatchedCharacterKey(string aggregatedKey, Galgame primaryGame, GalgameCharacter primaryCharacter)
    {
        if (aggregatedKey.StartsWith("bgm:", StringComparison.Ordinal) ||
            aggregatedKey.StartsWith("vndb:", StringComparison.Ordinal))
            return $"char:{aggregatedKey}";
        return $"char:local:{primaryGame.Uuid:N}:{primaryCharacter.Name.Trim()}";
    }

    public static List<BirthdayEntryItem> BuildBirthdayEntries(
        IEnumerable<AggregatedCharacterItem> characters,
        IEnumerable<Staff> staffs,
        BirthdayScope scope,
        DateTime today,
        string characterTypeLabel,
        string staffTypeLabel,
        Func<int, string> formatCountdown,
        Func<Staff, string> formatStaffSubtitle,
        IReadOnlySet<string>? watchedKeys = null)
    {
        List<BirthdayEntryItem> entries = [];

        if (scope is BirthdayScope.All or BirthdayScope.Characters)
        {
            foreach (AggregatedCharacterItem ch in characters)
            {
                if (!ch.HasBirthday) continue;
                int month = ch.BirthMonth!.Value;
                int day = ch.BirthDay!.Value;
                if (ComputeDaysUntilBirthday(month, day, today) is not { } daysUntil) continue;
                entries.Add(new BirthdayEntryItem
                {
                    WatchKey = ch.WatchKey,
                    DisplayName = ch.DisplayName,
                    Subtitle = ch.PrimaryGameName,
                    ImagePath = ch.ImagePath,
                    Month = month,
                    Day = day,
                    DaysUntil = daysUntil,
                    ProgressPercent = ComputeBirthdayProgressPercent(month, day, today),
                    IsStaff = false,
                    TypeLabel = characterTypeLabel,
                    CountdownLabel = formatCountdown(daysUntil),
                    Character = ch.PrimaryCharacter,
                    IsWatched = watchedKeys?.Contains(ch.WatchKey) ?? false,
                });
            }
        }

        if (scope is BirthdayScope.All or BirthdayScope.Staff)
        {
            foreach (Staff staff in staffs)
            {
                if (staff.BirthDate is not { } birthDate) continue;
                int month = birthDate.Month;
                int day = birthDate.Day;
                if (ComputeDaysUntilBirthday(month, day, today) is not { } daysUntil) continue;
                string watchKey = BuildWatchedStaffKey(staff);
                entries.Add(new BirthdayEntryItem
                {
                    WatchKey = watchKey,
                    DisplayName = staff.Name ?? "-",
                    Subtitle = formatStaffSubtitle(staff),
                    ImagePath = !string.IsNullOrWhiteSpace(staff.ImagePath)
                        ? staff.ImagePath
                        : Galgame.DefaultCharacterImagePath,
                    Month = month,
                    Day = day,
                    DaysUntil = daysUntil,
                    ProgressPercent = ComputeBirthdayProgressPercent(month, day, today),
                    IsStaff = true,
                    TypeLabel = staffTypeLabel,
                    CountdownLabel = formatCountdown(daysUntil),
                    Staff = staff,
                    IsWatched = watchedKeys?.Contains(watchKey) ?? false,
                });
            }
        }

        return entries;
    }

    public static List<BirthdayEntryItem> BuildWatchedBirthdayEntries(
        IEnumerable<AggregatedCharacterItem> characters,
        IEnumerable<Staff> staffs,
        IReadOnlySet<string> watchedKeys,
        DateTime today,
        string characterTypeLabel,
        string staffTypeLabel,
        Func<int, string> formatCountdown,
        Func<Staff, string> formatStaffSubtitle)
    {
        if (watchedKeys.Count == 0) return [];
        return BuildBirthdayEntries(
                characters,
                staffs,
                BirthdayScope.All,
                today,
                characterTypeLabel,
                staffTypeLabel,
                formatCountdown,
                formatStaffSubtitle,
                watchedKeys)
            .Where(entry => watchedKeys.Contains(entry.WatchKey))
            .OrderBy(entry => entry.DaysUntil)
            .ThenBy(entry => entry.IsStaff)
            .ThenBy(entry => entry.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static bool IsValidMonthDay(int month, int day)
    {
        if (month is < 1 or > 12 || day < 1) return false;
        // Validate against leap year 2000 so Feb 29 stays accepted while Feb 30 / Apr 31 are rejected.
        return day <= DateTime.DaysInMonth(2000, month);
    }

    private static string BuildCharacterKey(Galgame game, GalgameCharacter character, int index)
    {
        if (ExternalWebsiteHelper.TryParseBangumiId(
                ExternalWebsiteHelper.GetIdSafely(character.Ids, RssType.Bangumi)) is { } bgmId)
            return $"bgm:{bgmId}";

        if (NormalizeVndbCharacterId(ExternalWebsiteHelper.GetIdSafely(character.Ids, RssType.Vndb)) is { } vndbId)
            return $"vndb:{vndbId}";

        return $"local:{game.Uuid:N}:{index}";
    }

    private static string? NormalizeVndbCharacterId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return null;
        string trimmed = rawId.Trim();
        if (trimmed[0] is 'c' or 'C') trimmed = trimmed[1..];
        return long.TryParse(trimmed, out long id) && id > 0 ? $"c{id}" : null;
    }

    private static int ScoreCompleteness(GalgameCharacter ch)
    {
        int score = 0;
        if (TryExtractMonthDay(ch, out _, out _, out _)) score += 2;
        if (HasCustomImage(ch.PreviewImagePath) || HasCustomImage(ch.ImagePath)) score += 2;
        if (ch.Actors.Any(a => !MetadataLinkHelper.IsPlaceholderActor(a))) score += 1;
        if (!string.IsNullOrWhiteSpace(ch.Summary)) score += 1;
        return score;
    }

    private static (int? Year, int? Month, int? Day) ResolveBirthday(IEnumerable<GalgameCharacter> characters)
    {
        int? year = null;
        int? month = null;
        int? day = null;
        foreach (GalgameCharacter ch in characters)
        {
            if (TryExtractMonthDay(ch, out int? y, out int m, out int d))
            {
                if (month is null)
                {
                    month = m;
                    day = d;
                    year = y;
                }
                else if (year is null && y is not null)
                {
                    year = y;
                }
            }
        }
        return (year, month, day);
    }

    private static bool TryExtractMonthDay(GalgameCharacter ch, out int? year, out int month, out int day)
    {
        year = ch.BirthYear is > 0 ? ch.BirthYear : null;
        if (ch.BirthMon is { } m && ch.BirthDay is { } d && IsValidMonthDay(m, d))
        {
            month = m;
            day = d;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(ch.BirthDate))
        {
            Match match = MonthDayRegex().Match(ch.BirthDate);
            if (match.Success &&
                int.TryParse(match.Groups[1].Value, out int parsedM) &&
                int.TryParse(match.Groups[2].Value, out int parsedD) &&
                IsValidMonthDay(parsedM, parsedD))
            {
                month = parsedM;
                day = parsedD;
                return true;
            }
        }

        month = 0;
        day = 0;
        return false;
    }

    private static string ResolveImagePath(IEnumerable<GalgameCharacter> characters)
    {
        List<GalgameCharacter> list = characters.ToList();
        // 优先使用立绘/高清原图（PreviewImagePath 通常仅为 75x75 缩略图，在 132x156 卡片中会被放大变糊）
        foreach (GalgameCharacter ch in list)
        {
            if (HasCustomImage(ch.ImagePath))
                return ch.ImagePath;
        }
        foreach (GalgameCharacter ch in list)
        {
            if (HasCustomImage(ch.PreviewImagePath))
                return ch.PreviewImagePath;
        }
        return Galgame.DefaultCharacterImagePath;
    }

    private static bool HasCustomImage(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !string.Equals(path, Galgame.DefaultCharacterImagePath, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(path, Galgame.DefaultImagePath, StringComparison.OrdinalIgnoreCase);

    private static (Dictionary<int, Staff> ByBgmId, Dictionary<string, Staff> ByVndbId) BuildStaffIndex(
        IStaffService? staffService)
    {
        Dictionary<int, Staff> byBgmId = new();
        Dictionary<string, Staff> byVndbId = new(StringComparer.Ordinal);
        if (staffService is null) return (byBgmId, byVndbId);

        foreach (Staff staff in staffService.GetStaffs())
        {
            if (ExternalWebsiteHelper.TryParseBangumiId(
                    ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Bangumi)) is { } bgmId)
                byBgmId.TryAdd(bgmId, staff);

            if (MetadataLinkHelper.NormalizeVndbStaffId(
                    ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Vndb)) is { } vndbId)
                byVndbId.TryAdd(vndbId, staff);
        }

        return (byBgmId, byVndbId);
    }

    private static List<CharacterActorSummary> ResolveActors(
        IEnumerable<GalgameCharacter> characters,
        Dictionary<int, Staff> staffByBgmId,
        Dictionary<string, Staff> staffByVndbId)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<CharacterActorSummary> result = [];

        foreach (GalgameCharacter ch in characters)
        {
            foreach (CharacterActorRef actor in ch.Actors)
            {
                if (MetadataLinkHelper.IsPlaceholderActor(actor)) continue;
                int? bgmId = ExternalWebsiteHelper.TryParseBangumiId(actor.BangumiId);
                string? vndbId = MetadataLinkHelper.NormalizeVndbStaffId(actor.VndbId);

                Staff? localStaff = null;
                if (bgmId is not null)
                    staffByBgmId.TryGetValue(bgmId.Value, out localStaff);
                if (localStaff is null && vndbId is not null)
                    staffByVndbId.TryGetValue(vndbId, out localStaff);

                string dedupKey = bgmId is not null
                    ? $"bgm:{bgmId}"
                    : vndbId is not null
                        ? $"vndb:{vndbId}"
                        : $"name:{actor.Name.Trim()}";
                if (!seen.Add(dedupKey)) continue;

                string displayName = localStaff?.Name ?? actor.Name.Trim();
                if (string.IsNullOrWhiteSpace(displayName)) continue;

                result.Add(new CharacterActorSummary
                {
                    DisplayName = displayName,
                    LocalStaff = localStaff,
                });
            }
        }

        return result;
    }
}
