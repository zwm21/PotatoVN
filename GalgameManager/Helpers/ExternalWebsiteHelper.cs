using System.Globalization;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public static class ExternalWebsiteHelper
{
    public static Uri? TryGetStaffBangumiUri(Staff? staff) =>
        TryCreateBangumiPersonUri(GetIdSafely(staff?.Ids, RssType.Bangumi));

    public static Uri? TryGetStaffVndbUri(Staff? staff) =>
        TryCreateVndbEntityUri(GetIdSafely(staff?.Ids, RssType.Vndb), 's');

    public static Uri? TryGetProducerVndbUri(Producer? producer) =>
        TryCreateVndbEntityUri(producer?.Id, 'p');

    public static Uri? TryGetCategoryBangumiUri(Category? category) =>
        TryCreateBangumiPersonUri(GetIdSafely(category?.Ids, RssType.Bangumi));

    public static Uri? TryGetCategoryVndbUri(Category? category, Producer? producer) =>
        TryCreateVndbEntityUri(GetIdSafely(category?.Ids, RssType.Vndb), 'p') ?? TryGetProducerVndbUri(producer);

    public static int? TryParseBangumiId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return null;
        string trimmed = rawId.Trim();
        return int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : null;
    }

    public static string?[] SetId(string?[]? ids, RssType rssType, string? value)
    {
        var index = (int)rssType;
        var length = Math.Max(Math.Max(Galgame.PhraserNumber, index + 1), ids?.Length ?? 0);
        string?[] result = new string?[length];
        if (ids is not null)
            Array.Copy(ids, result, ids.Length);
        result[index] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return result;
    }

    public static string?[] MergeIds(string?[]? target, string?[]? source, bool overwriteExisting = false)
    {
        var length = Math.Max(Galgame.PhraserNumber, Math.Max(target?.Length ?? 0, source?.Length ?? 0));
        string?[] result = new string?[length];
        if (target is not null)
            Array.Copy(target, result, target.Length);
        if (source is null) return result;
        for (var i = 0; i < source.Length; i++)
        {
            string? incoming = source[i];
            if (string.IsNullOrWhiteSpace(incoming)) continue;
            if (overwriteExisting || string.IsNullOrWhiteSpace(result[i]))
                result[i] = incoming.Trim();
        }
        return result;
    }

    public static bool AreIdsEqual(string?[]? left, string?[]? right)
    {
        if (ReferenceEquals(left, right)) return true;
        var maxLength = Math.Max(left?.Length ?? 0, right?.Length ?? 0);
        for (var i = 0; i < maxLength; i++)
        {
            string? leftValue = left is not null && i < left.Length ? left[i] : null;
            string? rightValue = right is not null && i < right.Length ? right[i] : null;
            if (!string.Equals(leftValue, rightValue, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    public static Uri? TryCreateBangumiPersonUri(string? rawId)
    {
        var id = TryParseBangumiId(rawId);
        return id is null ? null : TryCreateHttpUri($"https://bgm.tv/person/{id}");
    }

    public static Uri? TryCreateVndbEntityUri(string? rawId, char prefix)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return null;
        char normalizedPrefix = char.ToLowerInvariant(prefix);
        string trimmed = rawId.Trim();
        // VNDB API 与本地导出通常已带 s/p 前缀，这里统一归一化避免拼出 /ss 或 /pp。
        if (char.ToLowerInvariant(trimmed[0]) == normalizedPrefix)
            trimmed = trimmed[1..];
        if (!long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return null;
        return TryCreateHttpUri($"https://vndb.org/{normalizedPrefix}{id}");
    }

    internal static string? GetIdSafely(string?[]? ids, RssType rssType)
    {
        var index = (int)rssType;
        if (ids is null || index < 0 || index >= ids.Length) return null;
        return ids[index];
    }

    private static Uri? TryCreateHttpUri(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" ? uri : null;
}
