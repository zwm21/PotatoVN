using System.Collections.ObjectModel;
using System.Text;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public static class MetadataComplementHelper
{
    public static bool IsMissingText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        string trimmed = value.Trim();
        return trimmed == "-" || string.Equals(trimmed, Galgame.DefaultString, StringComparison.Ordinal);
    }

    public static bool IsMissingGender(Gender gender) => gender == Gender.Unknown;

    public static bool IsMissingDate(DateTime value) => value == DateTime.MinValue;

    public static bool IsMissingBirthday(GalgameCharacter character) =>
        !(character.BirthMon is >= 1 and <= 12 && character.BirthDay is >= 1 and <= 31);

    public static string? NormalizePersonName(string? name)
    {
        if (IsMissingText(name)) return null;
        string normalized = name!.Trim().Normalize(NormalizationForm.FormKC);
        if (string.Equals(normalized, "null", StringComparison.OrdinalIgnoreCase)) return null;
        // Strip whitespace and common name middle dots so Bangumi ("A B") and VNDB ("A・B") match.
        string compact = new(normalized
            .Where(c => !char.IsWhiteSpace(c) && c is not ('・' or '･' or '·' or '•'))
            .ToArray());
        return compact.Length == 0 ? null : compact.ToLowerInvariant();
    }

    public static bool HasMissingGameOrCharacterFields(Galgame game, bool checkGameInfo, bool checkCharacters)
    {
        if (checkGameInfo)
        {
            if ((!game.Engine.IsLock && IsMissingText(game.Engine.Value)) ||
                (!game.ExpectedPlayTime.IsLock && IsMissingText(game.ExpectedPlayTime.Value)) ||
                (!game.ChineseName.IsLock && IsMissingText(game.ChineseName.Value)) ||
                (!game.OriginalName.IsLock && IsMissingText(game.OriginalName.Value)) ||
                (!game.Description.IsLock && IsMissingText(game.Description.Value)) ||
                (!game.Developer.IsLock && IsMissingText(game.Developer.Value)) ||
                (!game.ReleaseDate.IsLock && IsMissingDate(game.ReleaseDate.Value)) ||
                (!game.Rating.IsLock && game.Rating.Value <= 0) ||
                (!game.Tags.IsLock && (game.Tags.Value is null || game.Tags.Value.Count == 0)) ||
                game.RelatedGames.Count == 0)
            {
                return true;
            }
        }

        if (checkCharacters && game.Characters.Any(HasMissingCharacterFields))
            return true;

        return false;
    }

    public static bool HasMissingCharacterFields(GalgameCharacter character) =>
        string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(character.Ids, RssType.Bangumi)) ||
        string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(character.Ids, RssType.Vndb)) ||
        IsMissingBirthday(character) ||
        IsMissingGender(character.Gender) ||
        IsMissingText(character.Height) ||
        IsMissingText(character.Weight) ||
        IsMissingText(character.BWH) ||
        IsMissingText(character.BloodType) ||
        IsMissingText(character.Summary) ||
        IsMissingText(character.Relation) ||
        character.Actors.Count == 0 ||
        character.Appearances.Count == 0;

    public static bool HasMissingStaffFields(Staff staff) =>
        string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Bangumi)) ||
        string.IsNullOrWhiteSpace(ExternalWebsiteHelper.GetIdSafely(staff.Ids, RssType.Vndb)) ||
        IsMissingText(staff.JapaneseName) ||
        IsMissingText(staff.EnglishName) ||
        IsMissingText(staff.ChineseName) ||
        IsMissingGender(staff.Gender) ||
        IsMissingText(staff.Description) ||
        staff.BirthDate is null ||
        string.IsNullOrWhiteSpace(staff.ImagePath);

    public static int MergeMissingGameInfo(
        Galgame target,
        Galgame secondary,
        bool includeGameInfo = true,
        bool includeCharacters = true)
    {
        int merged = 0;
        string?[] nextIds = ExternalWebsiteHelper.MergeIds(target.Ids, secondary.Ids, overwriteExisting: false);
        if (!ExternalWebsiteHelper.AreIdsEqual(target.Ids, nextIds))
        {
            target.Ids = nextIds;
            merged++;
        }

        if (includeGameInfo)
        {
            merged += FillTextIfMissing(target.Engine, secondary.Engine.Value);
            merged += FillTextIfMissing(target.ExpectedPlayTime, secondary.ExpectedPlayTime.Value);
            merged += FillTextIfMissing(target.ChineseName, secondary.ChineseName.Value);
            merged += FillTextIfMissing(target.OriginalName, secondary.OriginalName.Value);
            merged += FillTextIfMissing(target.Description, secondary.Description.Value);
            merged += FillTextIfMissing(target.Developer, secondary.Developer.Value);

            if (!target.ReleaseDate.IsLock && IsMissingDate(target.ReleaseDate.Value) &&
                !IsMissingDate(secondary.ReleaseDate.Value))
            {
                target.ReleaseDate.Value = secondary.ReleaseDate.Value;
                merged++;
            }

            if (!target.Rating.IsLock && target.Rating.Value <= 0 && secondary.Rating.Value > 0)
            {
                target.Rating.Value = secondary.Rating.Value;
                merged++;
            }

            if (!target.Tags.IsLock &&
                (target.Tags.Value is null || target.Tags.Value.Count == 0) &&
                secondary.Tags.Value is { Count: > 0 })
            {
                target.Tags.Value ??= new ObservableCollection<string>();
                foreach (string tag in secondary.Tags.Value)
                {
                    if (!string.IsNullOrWhiteSpace(tag))
                        target.Tags.Value.Add(tag);
                }
                merged++;
            }

            if (target.RelatedGames.Count == 0 && secondary.RelatedGames.Count > 0)
            {
                target.RelatedGames = secondary.RelatedGames.ToList();
                merged++;
            }
        }

        if (includeCharacters && target.Characters.Count > 0 && secondary.Characters.Count > 0)
        {
            foreach ((GalgameCharacter primaryChar, GalgameCharacter secondaryChar) in
                     MatchCharacters(target.Characters, secondary.Characters))
            {
                if (MergeMissingCharacter(primaryChar, secondaryChar).Changed)
                    merged++;
            }
        }

        return merged;
    }

    public static List<(GalgameCharacter Primary, GalgameCharacter Secondary)> MatchCharacters(
        IEnumerable<GalgameCharacter> primaryChars,
        IEnumerable<GalgameCharacter> secondaryChars)
    {
        List<GalgameCharacter> primaryPool = primaryChars.ToList();
        List<GalgameCharacter> secondaryPool = secondaryChars.ToList();
        HashSet<int> matchedPrimary = [];
        HashSet<int> matchedSecondary = [];
        List<(GalgameCharacter Primary, GalgameCharacter Secondary)> pairs = [];

        // Pass 1: exact external ID match.
        for (int i = 0; i < primaryPool.Count; i++)
        {
            GalgameCharacter p = primaryPool[i];
            int? pBgm = ExternalWebsiteHelper.TryParseBangumiId(ExternalWebsiteHelper.GetIdSafely(p.Ids, RssType.Bangumi));
            string? pVndb = NormalizeVndbCharacterId(ExternalWebsiteHelper.GetIdSafely(p.Ids, RssType.Vndb));
            if (pBgm is null && pVndb is null) continue;

            for (int j = 0; j < secondaryPool.Count; j++)
            {
                if (matchedSecondary.Contains(j)) continue;
                GalgameCharacter s = secondaryPool[j];
                int? sBgm = ExternalWebsiteHelper.TryParseBangumiId(ExternalWebsiteHelper.GetIdSafely(s.Ids, RssType.Bangumi));
                string? sVndb = NormalizeVndbCharacterId(ExternalWebsiteHelper.GetIdSafely(s.Ids, RssType.Vndb));
                if ((pBgm is not null && pBgm == sBgm) ||
                    (pVndb is not null && string.Equals(pVndb, sVndb, StringComparison.Ordinal)))
                {
                    pairs.Add((p, s));
                    matchedPrimary.Add(i);
                    matchedSecondary.Add(j);
                    break;
                }
            }
        }

        // Pass 2: strictly unique normalized name match on both sides.
        Dictionary<string, List<int>> primaryByName = [];
        for (int i = 0; i < primaryPool.Count; i++)
        {
            if (matchedPrimary.Contains(i)) continue;
            if (NormalizePersonName(primaryPool[i].Name) is not { } key) continue;
            if (!primaryByName.TryGetValue(key, out List<int>? list))
                primaryByName[key] = list = [];
            list.Add(i);
        }

        Dictionary<string, List<int>> secondaryByName = [];
        for (int j = 0; j < secondaryPool.Count; j++)
        {
            if (matchedSecondary.Contains(j)) continue;
            if (NormalizePersonName(secondaryPool[j].Name) is not { } key) continue;
            if (!secondaryByName.TryGetValue(key, out List<int>? list))
                secondaryByName[key] = list = [];
            list.Add(j);
        }

        foreach ((string key, List<int> pIndices) in primaryByName)
        {
            if (pIndices.Count != 1) continue;
            if (!secondaryByName.TryGetValue(key, out List<int>? sIndices) || sIndices.Count != 1) continue;
            int pi = pIndices[0];
            int si = sIndices[0];
            pairs.Add((primaryPool[pi], secondaryPool[si]));
            matchedPrimary.Add(pi);
            matchedSecondary.Add(si);
        }

        return pairs;
    }

    public static (bool Changed, bool NeedsImageDownload) MergeMissingCharacter(
        GalgameCharacter target,
        GalgameCharacter secondary)
    {
        bool changed = false;
        string?[] nextIds = ExternalWebsiteHelper.MergeIds(target.Ids, secondary.Ids, overwriteExisting: false);
        if (!ExternalWebsiteHelper.AreIdsEqual(target.Ids, nextIds))
        {
            target.Ids = nextIds;
            changed = true;
        }

        if (IsMissingBirthday(target) && !IsMissingBirthday(secondary))
        {
            target.BirthMon = secondary.BirthMon;
            target.BirthDay = secondary.BirthDay;
            if (target.BirthYear is null && secondary.BirthYear is > 0)
                target.BirthYear = secondary.BirthYear;
            target.BirthDate = !IsMissingText(secondary.BirthDate)
                ? secondary.BirthDate
                : $"{secondary.BirthMon}月{secondary.BirthDay}日";
            changed = true;
        }
        else if (!IsMissingBirthday(target) && target.BirthYear is null && secondary.BirthYear is > 0)
        {
            target.BirthYear = secondary.BirthYear;
            changed = true;
        }

        if (IsMissingGender(target.Gender) && !IsMissingGender(secondary.Gender))
        {
            target.Gender = secondary.Gender;
            changed = true;
        }

        if (IsMissingText(target.Height) && !IsMissingText(secondary.Height))
        {
            target.Height = secondary.Height;
            changed = true;
        }
        if (IsMissingText(target.Weight) && !IsMissingText(secondary.Weight))
        {
            target.Weight = secondary.Weight;
            changed = true;
        }
        if (IsMissingText(target.BWH) && !IsMissingText(secondary.BWH))
        {
            target.BWH = secondary.BWH;
            changed = true;
        }
        if (IsMissingText(target.BloodType) && !IsMissingText(secondary.BloodType))
        {
            target.BloodType = secondary.BloodType;
            changed = true;
        }
        if (IsMissingText(target.Summary) && !IsMissingText(secondary.Summary))
        {
            target.Summary = secondary.Summary;
            changed = true;
        }
        if (IsMissingText(target.Relation) && !IsMissingText(secondary.Relation))
        {
            target.Relation = secondary.Relation;
            changed = true;
        }
        if (target.Actors.Count == 0 && secondary.Actors.Count > 0)
        {
            target.Actors = secondary.Actors.ToList();
            changed = true;
        }
        if (target.Appearances.Count == 0 && secondary.Appearances.Count > 0)
        {
            target.Appearances = secondary.Appearances.ToList();
            changed = true;
        }

        bool needsImage =
            (string.IsNullOrWhiteSpace(target.ImagePath) ||
             string.Equals(target.ImagePath, Galgame.DefaultCharacterImagePath, StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(secondary.ImageUrl);

        return (changed, needsImage);
    }

    public static string? MatchStaffIdFromCandidates(
        Staff staff,
        IEnumerable<(string Id, IEnumerable<string?> Names)> candidates)
    {
        HashSet<string> staffNames = new(StringComparer.Ordinal);
        void AddName(string? raw)
        {
            if (NormalizePersonName(raw) is { } key)
                staffNames.Add(key);
        }

        AddName(staff.JapaneseName);
        AddName(staff.ChineseName);
        AddName(staff.EnglishName);
        foreach (string alias in staff.Aliases)
            AddName(alias);
        if (staffNames.Count == 0) return null;

        HashSet<string> matchedIds = new(StringComparer.Ordinal);
        foreach ((string id, IEnumerable<string?> names) in candidates)
        {
            if (string.IsNullOrWhiteSpace(id)) continue;
            if (names.Any(n => NormalizePersonName(n) is { } key && staffNames.Contains(key)))
                matchedIds.Add(id.Trim());
        }

        return matchedIds.Count == 1 ? matchedIds.First() : null;
    }

    public static bool MergeMissingStaff(Staff target, Staff secondary)
    {
        bool changed = false;
        string?[] nextIds = ExternalWebsiteHelper.MergeIds(target.Ids, secondary.Ids, overwriteExisting: false);
        if (!ExternalWebsiteHelper.AreIdsEqual(target.Ids, nextIds))
        {
            target.Ids = nextIds;
            changed = true;
        }

        if (IsMissingText(target.JapaneseName) && !IsMissingText(secondary.JapaneseName))
        {
            target.JapaneseName = secondary.JapaneseName;
            changed = true;
        }
        if (IsMissingText(target.EnglishName) && !IsMissingText(secondary.EnglishName))
        {
            target.EnglishName = secondary.EnglishName;
            changed = true;
        }
        if (IsMissingText(target.ChineseName) && !IsMissingText(secondary.ChineseName))
        {
            target.ChineseName = secondary.ChineseName;
            changed = true;
        }

        if (secondary.Aliases.Count > 0)
        {
            HashSet<string> seen = new(StringComparer.Ordinal);
            void Track(string? value)
            {
                if (NormalizePersonName(value) is { } key)
                    seen.Add(key);
            }

            Track(target.JapaneseName);
            Track(target.EnglishName);
            Track(target.ChineseName);
            foreach (string existing in target.Aliases)
                Track(existing);

            foreach (string alias in secondary.Aliases)
            {
                if (IsMissingText(alias)) continue;
                string trimmed = alias.Trim();
                if (NormalizePersonName(trimmed) is { } key && seen.Add(key))
                {
                    target.Aliases.Add(trimmed);
                    changed = true;
                }
            }
        }

        if (IsMissingGender(target.Gender) && !IsMissingGender(secondary.Gender))
        {
            target.Gender = secondary.Gender;
            changed = true;
        }

        if ((target.Career.Count == 0 || target.Career.All(c => c == Career.Unknown)) &&
            secondary.Career.Any(c => c != Career.Unknown))
        {
            target.Career.Clear();
            foreach (Career career in secondary.Career.Distinct())
                target.Career.Add(career);
            changed = true;
        }

        if (IsMissingText(target.Description) && !IsMissingText(secondary.Description))
        {
            target.Description = secondary.Description;
            changed = true;
        }

        if (target.BirthDate is null && secondary.BirthDate is not null)
        {
            target.BirthDate = secondary.BirthDate;
            changed = true;
        }

        if (IsMissingText(target.ImageUrl) && !IsMissingText(secondary.ImageUrl))
        {
            target.ImageUrl = secondary.ImageUrl;
            changed = true;
        }

        return changed;
    }

    private static int FillTextIfMissing(LockableProperty<string> target, string? candidate)
    {
        if (target.IsLock || !IsMissingText(target.Value) || IsMissingText(candidate))
            return 0;
        target.Value = candidate!;
        return 1;
    }

    private static string? NormalizeVndbCharacterId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return null;
        string trimmed = rawId.Trim();
        if (trimmed[0] is 'c' or 'C') trimmed = trimmed[1..];
        return long.TryParse(trimmed, out long id) && id > 0 ? $"c{id}" : null;
    }
}
