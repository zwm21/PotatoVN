using System.Globalization;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public enum ExternalIdKind
{
    BangumiPerson,
    BangumiCharacter,
    VndbStaff,
    VndbProducer,
    VndbCharacter,
}

public enum ExternalIdParseError
{
    None,
    InvalidId,
    InvalidScheme,
    DomainMismatch,
    PathMismatch,
}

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

    public static Uri? TryGetGalgameBangumiUri(Galgame? galgame) =>
        TryCreateBangumiSubjectUri(GetIdSafely(galgame?.Ids, RssType.Bangumi));

    public static Uri? TryGetGalgameVndbUri(Galgame? galgame) =>
        TryCreateVndbEntityUri(GetIdSafely(galgame?.Ids, RssType.Vndb), 'v');

    public static Uri? TryGetGalgameSteamUri(Galgame? galgame) =>
        TryCreateSteamAppUri(GetIdSafely(galgame?.Ids, RssType.Steam));

    public static Uri? TryGetCharacterBangumiUri(GalgameCharacter? character) =>
        TryCreateBangumiCharacterUri(GetIdSafely(character?.Ids, RssType.Bangumi));

    public static Uri? TryGetCharacterVndbUri(GalgameCharacter? character) =>
        TryCreateVndbEntityUri(GetIdSafely(character?.Ids, RssType.Vndb), 'c');

    public static int? TryParseBangumiId(string? rawId)
    {
        return TryParsePositiveId(rawId, null, out var id) && id <= int.MaxValue
            ? (int)id
            : null;
    }

    public static bool TryParseExternalId(
        string? rawInput,
        ExternalIdKind kind,
        out string? normalizedId,
        out ExternalIdParseError error)
    {
        normalizedId = null;
        error = ExternalIdParseError.None;
        if (string.IsNullOrWhiteSpace(rawInput)) return true;

        string input = rawInput.Trim();
        if (Uri.TryCreate(input, UriKind.Absolute, out Uri? uri))
        {
            if (uri.Scheme is not ("http" or "https"))
            {
                error = ExternalIdParseError.InvalidScheme;
                return false;
            }

            string[] allowedDomains = kind is ExternalIdKind.BangumiPerson or ExternalIdKind.BangumiCharacter
                ? ["bgm.tv", "bangumi.tv", "chii.in"]
                : ["vndb.org"];
            if (!allowedDomains.Any(domain => HostMatches(uri.Host, domain)))
            {
                error = ExternalIdParseError.DomainMismatch;
                return false;
            }

            string[] segments = uri.AbsolutePath.Trim('/').Split('/');
            if (kind is ExternalIdKind.BangumiPerson or ExternalIdKind.BangumiCharacter)
            {
                string expectedSegment = kind == ExternalIdKind.BangumiPerson ? "person" : "character";
                if (segments.Length != 2 || !segments[0].Equals(expectedSegment, StringComparison.OrdinalIgnoreCase))
                {
                    error = ExternalIdParseError.PathMismatch;
                    return false;
                }
                input = segments[1];
            }
            else
            {
                if (segments.Length != 1)
                {
                    error = ExternalIdParseError.PathMismatch;
                    return false;
                }
                input = segments[0];
            }
        }
        else if (input.Contains("://", StringComparison.Ordinal))
        {
            error = ExternalIdParseError.InvalidScheme;
            return false;
        }

        return TryNormalizeExternalId(input, kind, out normalizedId, out error);
    }

    private static bool TryNormalizeExternalId(
        string rawId,
        ExternalIdKind kind,
        out string? normalizedId,
        out ExternalIdParseError error)
    {
        normalizedId = null;
        error = ExternalIdParseError.InvalidId;
        string value = rawId.Trim();

        if (kind is ExternalIdKind.BangumiPerson or ExternalIdKind.BangumiCharacter)
        {
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                return false;
            normalizedId = id.ToString(CultureInfo.InvariantCulture);
            error = ExternalIdParseError.None;
            return true;
        }

        char expectedPrefix = kind switch
        {
            ExternalIdKind.VndbStaff => 's',
            ExternalIdKind.VndbProducer => 'p',
            ExternalIdKind.VndbCharacter => 'c',
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        if (value.Length > 0 && char.IsLetter(value[0]))
        {
            if (char.ToLowerInvariant(value[0]) != expectedPrefix)
            {
                error = ExternalIdParseError.PathMismatch;
                return false;
            }
            value = value[1..];
        }

        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var entityId) || entityId <= 0)
            return false;

        normalizedId = kind == ExternalIdKind.VndbCharacter
            ? entityId.ToString(CultureInfo.InvariantCulture)
            : $"{expectedPrefix}{entityId.ToString(CultureInfo.InvariantCulture)}";
        error = ExternalIdParseError.None;
        return true;
    }

    private static bool HostMatches(string host, string domain) =>
        host.Equals(domain, StringComparison.OrdinalIgnoreCase)
        || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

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

    internal static Uri? TryCreateBangumiSubjectUri(string? rawId)
    {
        var id = TryParseBangumiId(rawId);
        return id is null ? null : TryCreateHttpUri($"https://bgm.tv/subject/{id}");
    }

    private static Uri? TryCreateBangumiCharacterUri(string? rawId)
    {
        var id = TryParseBangumiId(rawId);
        return id is null ? null : TryCreateHttpUri($"https://bgm.tv/character/{id}");
    }

    public static Uri? TryCreateVndbEntityUri(string? rawId, char prefix)
    {
        if (!TryParsePositiveId(rawId, prefix, out var id)) return null;
        return TryCreateHttpUri($"https://vndb.org/{char.ToLowerInvariant(prefix)}{id}");
    }

    private static Uri? TryCreateSteamAppUri(string? rawId)
    {
        return TryParsePositiveId(rawId, null, out var id)
            ? TryCreateHttpUri($"https://store.steampowered.com/app/{id}")
            : null;
    }

    private static bool TryParsePositiveId(string? rawId, char? expectedPrefix, out long id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(rawId)) return false;
        string trimmed = rawId.Trim();
        if (expectedPrefix is char prefix && char.ToLowerInvariant(trimmed[0]) == char.ToLowerInvariant(prefix))
            trimmed = trimmed[1..];
        return long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    internal static string? NormalizeVndbId(string? rawId) =>
        TryParsePositiveId(rawId, 'v', out long id)
            ? "v" + id.ToString(CultureInfo.InvariantCulture)
            : null;

    internal static string? GetIdSafely(string?[]? ids, RssType rssType)
    {
        var index = (int)rssType;
        if (ids is null || index < 0 || index >= ids.Length) return null;
        return ids[index];
    }

    private static Uri? TryCreateHttpUri(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" ? uri : null;
}
