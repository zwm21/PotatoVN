using System.Security.Cryptography;
using System.Text;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

/// <summary>
/// 派生分类组的纯计算与排序辅助逻辑（不依赖 UI 与 DI）
/// </summary>
public static class CategoryDerivationHelper
{
    private static readonly DateTime FallbackSentinelDate = new(1900, 1, 1);

    public static readonly Guid ReleaseYearGroupId = new("10000000-0000-0000-0000-000000000001");
    public static readonly Guid TagGroupId = new("10000000-0000-0000-0000-000000000002");
    public static readonly Guid PlayTimeGroupId = new("10000000-0000-0000-0000-000000000003");
    public static readonly Guid StaffGroupId = new("10000000-0000-0000-0000-000000000004");
    public static readonly Guid SeiyuGroupId = new("10000000-0000-0000-0000-000000000005");

    public static readonly Guid UnknownYearCategoryId = CreateDeterministicGuid("ReleaseYear:Unknown");

    public static bool IsVirtualGroupType(CategoryGroupType type) =>
        type is CategoryGroupType.ReleaseYear
            or CategoryGroupType.Tag
            or CategoryGroupType.PlayTime
            or CategoryGroupType.Staff
            or CategoryGroupType.Seiyu;

    public static bool IsVirtualGroupId(Guid id) =>
        id == ReleaseYearGroupId
        || id == TagGroupId
        || id == PlayTimeGroupId
        || id == StaffGroupId
        || id == SeiyuGroupId;

    public static int? TryGetReleaseYear(Galgame? game) =>
        game is null ? null : TryGetReleaseYear(game.ReleaseDate.Value);

    public static int? TryGetReleaseYear(DateTime releaseDate)
    {
        // DateTime.MinValue、年份为1（仅月日占位）及 DateTimeExtensions.ToDateTime 失败哨兵 1900-01-01 均视为无有效发售年份
        if (releaseDate == DateTime.MinValue || releaseDate.Year <= 1 || releaseDate.Date == FallbackSentinelDate)
            return null;
        return releaseDate.Year;
    }

    public static PlayTimeBucket GetPlayTimeBucket(int totalPlayTimeMinutes) => totalPlayTimeMinutes switch
    {
        <= 0 => PlayTimeBucket.Zero,
        < 120 => PlayTimeBucket.Under2Hours,
        < 600 => PlayTimeBucket.From2To10Hours,
        < 1800 => PlayTimeBucket.From10To30Hours,
        _ => PlayTimeBucket.Over30Hours,
    };

    public static Guid GetReleaseYearCategoryId(int? year) =>
        year.HasValue ? CreateDeterministicGuid($"ReleaseYear:{year.Value}") : UnknownYearCategoryId;

    public static Guid GetTagCategoryId(string tag) => CreateDeterministicGuid($"Tag:{tag}");

    public static Guid GetPlayTimeBucketCategoryId(PlayTimeBucket bucket) =>
        CreateDeterministicGuid($"PlayTime:{bucket}");

    public static PlayTimeBucket? GetPlayTimeBucketFromId(Guid id)
    {
        foreach (PlayTimeBucket bucket in Enum.GetValues<PlayTimeBucket>())
        {
            if (GetPlayTimeBucketCategoryId(bucket) == id)
                return bucket;
        }
        return null;
    }

    public static int? ParseReleaseYearFromCategory(Category category)
    {
        if (category.Id == UnknownYearCategoryId) return null;
        return int.TryParse(category.Name, out var year) ? year : null;
    }

    public static Guid CreateDeterministicGuid(string key)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return new Guid(bytes.AsSpan(0, 16));
    }

    public static string SelectRepresentativeImage(IEnumerable<Galgame> games)
    {
        Galgame? best = null;
        foreach (Galgame game in games)
        {
            if (string.IsNullOrEmpty(game.ImagePath.Value) || game.ImagePath.Value == Galgame.DefaultImagePath)
                continue;
            if (best is null)
            {
                best = game;
                continue;
            }

            int comparison = game.LastPlayTime.CompareTo(best.LastPlayTime);
            if (comparison < 0) continue;
            if (comparison == 0)
            {
                comparison = game.Rating.Value.CompareTo(best.Rating.Value);
                if (comparison < 0) continue;
                if (comparison == 0 &&
                    StringComparer.CurrentCultureIgnoreCase.Compare(game.Name.Value, best.Name.Value) >= 0)
                    continue;
            }
            best = game;
        }
        return best?.ImagePath.Value ?? string.Empty;
    }

    public static string ResolveDisplayImagePath(Category? category, bool allowRepresentativeFallback)
    {
        if (category is null) return string.Empty;
        if (!string.IsNullOrWhiteSpace(category.ImagePath)) return category.ImagePath;
        return allowRepresentativeFallback ? SelectRepresentativeImage(category.GalgamesX) : string.Empty;
    }

    public static List<Category> SortCategories(
        IEnumerable<Category> categories,
        CategoryGroupType groupType,
        CategorySortKey sortKey,
        bool descending)
    {
        List<Category> list = categories.ToList();
        switch (sortKey)
        {
            case CategorySortKey.Name:
                list.Sort((a, b) =>
                {
                    var cmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    if (descending) cmp = -cmp;
                    return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
                });
                return list;

            case CategorySortKey.GameCount:
                list.Sort((a, b) =>
                {
                    var cmp = a.GalgamesX.Count.CompareTo(b.GalgamesX.Count);
                    if (descending) cmp = -cmp;
                    if (cmp != 0) return cmp;
                    cmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
                });
                return list;

            case CategorySortKey.LastPlayed:
                list.Sort((a, b) =>
                {
                    var cmp = a.LastPlayed.CompareTo(b.LastPlayed);
                    if (descending) cmp = -cmp;
                    if (cmp != 0) return cmp;
                    cmp = b.GalgamesX.Count.CompareTo(a.GalgamesX.Count);
                    if (cmp != 0) return cmp;
                    cmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
                });
                return list;

            case CategorySortKey.Default:
            default:
                return SortByDefaultOrder(list, groupType);
        }
    }

    private static List<Category> SortByDefaultOrder(List<Category> list, CategoryGroupType groupType)
    {
        switch (groupType)
        {
            case CategoryGroupType.ReleaseYear:
                list.Sort((a, b) =>
                {
                    int? yearA = ParseReleaseYearFromCategory(a);
                    int? yearB = ParseReleaseYearFromCategory(b);
                    return (yearA, yearB) switch
                    {
                        (null, null) => 0,
                        (null, _) => 1,
                        (_, null) => -1,
                        (int ya, int yb) => yb.CompareTo(ya),
                    };
                });
                return list;

            case CategoryGroupType.PlayTime:
                list.Sort((a, b) =>
                {
                    int orderA = (int?)GetPlayTimeBucketFromId(a.Id) ?? int.MaxValue;
                    int orderB = (int?)GetPlayTimeBucketFromId(b.Id) ?? int.MaxValue;
                    return orderA.CompareTo(orderB);
                });
                return list;

            case CategoryGroupType.Tag:
            case CategoryGroupType.Staff:
            case CategoryGroupType.Seiyu:
            case CategoryGroupType.Developer:
                list.Sort((a, b) =>
                {
                    var cmp = b.GalgamesX.Count.CompareTo(a.GalgamesX.Count);
                    if (cmp != 0) return cmp;
                    cmp = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
                    return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
                });
                return list;

            default:
                return list;
        }
    }
}
