using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public sealed partial class StaffExternalGameWork : ObservableObject
{
    public string? BangumiId { get; }
    public string Name { get; }
    public string? NameCn { get; }
    public string? ImageUrl { get; }
    public string? DetailText { get; }
    public string? FullDetailText { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInLibrary))]
    [NotifyPropertyChangedFor(nameof(CanAddAsVirtualGame))]
    [NotifyPropertyChangedFor(nameof(CardOpacity))]
    [NotifyPropertyChangedFor(nameof(CoverSource))]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(TooltipText))]
    private Galgame? _localGame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoverSource))]
    private string? _resolvedImageUrl;

    public StaffExternalGameWork(
        string? bangumiId,
        string name,
        string? nameCn,
        string? imageUrl,
        string? detailText,
        Galgame? localGame,
        string? fullDetailText = null)
    {
        BangumiId = bangumiId;
        Name = name;
        NameCn = nameCn;
        ImageUrl = imageUrl;
        DetailText = detailText;
        _localGame = localGame;
        FullDetailText = fullDetailText;
    }

    public string DisplayName => LocalGame?.Name.Value ?? (!string.IsNullOrWhiteSpace(NameCn) ? NameCn : Name);
    public string? CoverSource =>
        !string.IsNullOrWhiteSpace(LocalGame?.ImagePath.Value) &&
        !string.Equals(LocalGame.ImagePath.Value, Galgame.DefaultImagePath, StringComparison.OrdinalIgnoreCase)
            ? LocalGame.ImagePath.Value
            : ResolvedImageUrl;
    public bool IsInLibrary => LocalGame is not null;
    public bool CanAddAsVirtualGame =>
        !IsInLibrary && ExternalVirtualGameHelper.CanAddAsVirtualGame(BangumiId, null);
    public double CardOpacity => IsInLibrary ? 1.0 : 0.58;
    public void RefreshLocalGameCover() => OnPropertyChanged(nameof(CoverSource));
    public Uri? ExternalUri => ExternalWebsiteHelper.TryCreateBangumiSubjectUri(BangumiId);
    public string TooltipText
    {
        get
        {
            string? detail = !string.IsNullOrWhiteSpace(FullDetailText) ? FullDetailText : DetailText;
            return string.IsNullOrWhiteSpace(detail) ? DisplayName : $"{DisplayName}\n{detail}";
        }
    }
}

public static class MetadataLinkHelper
{
    // Bangumi community placeholder person ("没有人" / "誰もいない") used for unvoiced characters.
    public const int BangumiNoVoicePersonId = 16194;

    public static bool IsPlaceholderActor(CharacterActorRef actor) =>
        ExternalWebsiteHelper.TryParseBangumiId(actor.BangumiId) == BangumiNoVoicePersonId;
    public static int GetCharacterRelationRank(string? relation)
    {
        if (string.IsNullOrWhiteSpace(relation)) return 5;
        string trimmed = relation.Trim();
        if (trimmed.Contains("主角", StringComparison.Ordinal)) return 0;
        if (trimmed.Contains("主要", StringComparison.Ordinal)) return 1;
        if (trimmed.Contains("配角", StringComparison.Ordinal)) return 2;
        if (trimmed.Contains("次要", StringComparison.Ordinal)) return 3;
        if (trimmed.Contains("客串", StringComparison.Ordinal) ||
            trimmed.Contains("仅出现", StringComparison.Ordinal) ||
            trimmed.Contains("闲角", StringComparison.Ordinal))
            return 4;
        return 5;
    }

    public static bool IsPrimaryCharacterRelation(string? relation) =>
        GetCharacterRelationRank(relation) <= 1;

    public static List<GalgameCharacter> SortCharacters(IEnumerable<GalgameCharacter> characters) =>
        characters
            .Select((character, index) => (character, index, rank: GetCharacterRelationRank(character.Relation)))
            .OrderBy(item => item.rank)
            .ThenBy(item => item.index)
            .Select(item => item.character)
            .ToList();

    public static Galgame? FindLocalGame(IEnumerable<Galgame> games, string? bangumiId, string? vndbId)
    {
        int? targetBgmId = ExternalWebsiteHelper.TryParseBangumiId(bangumiId);
        string? targetVndbId = ExternalWebsiteHelper.NormalizeVndbId(vndbId);
        if (targetBgmId is null && targetVndbId is null) return null;

        foreach (Galgame game in games)
        {
            if (targetBgmId is not null)
            {
                int? gameBgmId = ExternalWebsiteHelper.TryParseBangumiId(
                    ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Bangumi));
                if (gameBgmId == targetBgmId) return game;
            }
            if (targetVndbId is not null)
            {
                string? gameVndbId = ExternalWebsiteHelper.NormalizeVndbId(
                    ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Vndb));
                if (string.Equals(gameVndbId, targetVndbId, StringComparison.Ordinal)) return game;
            }
        }

        return null;
    }

    public static Staff? FindLocalStaff(IStaffService staffService, string? bangumiId, string? vndbId)
    {
        int? targetBgmId = ExternalWebsiteHelper.TryParseBangumiId(bangumiId);
        string? targetVndbId = ExternalWebsiteHelper.TryCreateVndbEntityUri(vndbId, 's') is not null
            ? NormalizeVndbStaffId(vndbId)
            : null;
        if (targetBgmId is null && targetVndbId is null) return null;

        foreach (Staff staff in staffService.GetStaffs())
        {
            if (targetBgmId is not null &&
                ExternalWebsiteHelper.TryParseBangumiId(
                    ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Bangumi)) == targetBgmId)
                return staff;
            if (targetVndbId is not null &&
                string.Equals(NormalizeVndbStaffId(ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Vndb)),
                    targetVndbId, StringComparison.Ordinal))
                return staff;
        }

        return null;
    }

    public static bool DoesActorMatchStaff(CharacterActorRef actor, Staff staff)
    {
        int? actorBgmId = ExternalWebsiteHelper.TryParseBangumiId(actor.BangumiId);
        int? staffBgmId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Bangumi));
        if (actorBgmId is not null && staffBgmId is not null && actorBgmId == staffBgmId)
            return true;

        string? actorVndbId = NormalizeVndbStaffId(actor.VndbId);
        string? staffVndbId = NormalizeVndbStaffId(
            ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Vndb));
        return actorVndbId is not null && staffVndbId is not null &&
               string.Equals(actorVndbId, staffVndbId, StringComparison.Ordinal);
    }

    public static List<GalgameCharacter> GetVoicedCharactersInGame(Galgame game, Staff staff) =>
        game.Characters
            .Where(character => character.Actors.Any(actor => !IsPlaceholderActor(actor) && DoesActorMatchStaff(actor, staff)))
            .ToList();

    public static (string? Subtitle, List<string> Aliases) BuildStaffDisplayAliases(Staff? staff)
    {
        if (staff is null) return (null, []);
        string? primary = staff.Name?.Trim();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(primary))
            seen.Add(NormalizeAliasKey(primary));

        List<string> subtitleParts = [];
        foreach (string? candidate in new[] { staff.ChineseName, staff.JapaneseName, staff.EnglishName })
        {
            string? trimmed = candidate?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(NormalizeAliasKey(trimmed))) continue;
            subtitleParts.Add(trimmed);
        }

        List<string> aliases = [];
        foreach (string rawAlias in staff.Aliases)
        {
            string trimmed = rawAlias.Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(NormalizeAliasKey(trimmed))) continue;
            aliases.Add(trimmed);
        }

        return (subtitleParts.Count > 0 ? string.Join(" / ", subtitleParts) : null, aliases);
    }

    private static string NormalizeAliasKey(string value) =>
        new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());

    public static List<StaffExternalGameWork> BuildExternalGameWorks(
        IEnumerable<PersonCharacterDto> characters,
        IEnumerable<PersonSubjectDto> subjects,
        IEnumerable<Galgame> localGames,
        IReadOnlySet<Guid> alreadyLinkedGameIds,
        Func<int, string>? formatMoreDetails = null)
    {
        List<Galgame> localGameList = localGames.ToList();
        Dictionary<int, (string Name, string NameCn, string? ImageUrl, List<string> Details)> merged = new();
        List<int> order = [];

        foreach (PersonCharacterDto ch in characters)
        {
            if (ch.subject_type != 4 || ch.subject_id <= 0) continue;
            if (!merged.TryGetValue(ch.subject_id, out var entry))
            {
                // /v0/persons/{id}/characters only carries character avatars; leave game cover null
                // so StaffViewModel resolves direct lain.bgm.tv URLs via authenticated BgmPhraser.
                entry = (ch.subject_name, ch.subject_name_cn, null, []);
                order.Add(ch.subject_id);
            }
            string detail = string.IsNullOrWhiteSpace(ch.staff) ? ch.name : $"{ch.name} · {ch.staff}";
            if (!string.IsNullOrWhiteSpace(detail) && !entry.Details.Contains(detail, StringComparer.Ordinal))
                entry.Details.Add(detail);
            merged[ch.subject_id] = entry;
        }

        foreach (PersonSubjectDto sub in subjects)
        {
            if (sub.type != 4 || sub.id <= 0) continue;
            if (!merged.TryGetValue(sub.id, out var entry))
            {
                string? cover = string.IsNullOrWhiteSpace(sub.image) ? null : sub.image;
                entry = (sub.name, sub.name_cn, cover, []);
                order.Add(sub.id);
            }
            else if (!string.IsNullOrWhiteSpace(sub.image))
            {
                entry.ImageUrl = sub.image;
            }
            if (!string.IsNullOrWhiteSpace(sub.staff) && !entry.Details.Contains(sub.staff, StringComparer.Ordinal))
                entry.Details.Add(sub.staff);
            merged[sub.id] = entry;
        }

        List<StaffExternalGameWork> result = [];
        foreach (int subjectId in order)
        {
            var entry = merged[subjectId];
            string bgmId = subjectId.ToString();
            Galgame? localGame = FindLocalGame(localGameList, bgmId, null);
            if (localGame is not null && alreadyLinkedGameIds.Contains(localGame.Uuid))
                continue;
            string? fullDetail = entry.Details.Count > 0 ? string.Join("、", entry.Details) : null;
            string? detail = entry.Details.Count > 0 ? string.Join("、", entry.Details.Take(2)) : null;
            if (entry.Details.Count > 2)
                detail += formatMoreDetails?.Invoke(entry.Details.Count) ?? $" ({entry.Details.Count})";
            result.Add(new StaffExternalGameWork(
                bgmId,
                entry.Name,
                string.IsNullOrWhiteSpace(entry.NameCn) ? null : entry.NameCn,
                entry.ImageUrl,
                detail,
                localGame,
                fullDetail));
        }

        return result;
    }

    public static string? NormalizeVndbStaffId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return null;
        string trimmed = rawId.Trim();
        if (trimmed[0] is 's' or 'S') trimmed = trimmed[1..];
        return long.TryParse(trimmed, out long id) && id > 0 ? $"s{id}" : null;
    }
}
