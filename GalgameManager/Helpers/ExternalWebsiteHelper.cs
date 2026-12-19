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

    public static Uri? TryCreateBangumiPersonUri(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId)) return null;
        string trimmed = rawId.Trim();
        if (!long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return null;
        return TryCreateHttpUri($"https://bgm.tv/person/{id}");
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

    private static string? GetIdSafely(string?[]? ids, RssType rssType)
    {
        var index = (int)rssType;
        if (ids is null || index < 0 || index >= ids.Length) return null;
        return ids[index];
    }

    private static Uri? TryCreateHttpUri(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" ? uri : null;
}
