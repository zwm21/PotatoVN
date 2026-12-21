using GalgameManager.Models;
using LiteDB;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Helpers;

/// <summary>
/// 托管资源路径契约：持久化时相对于 UserData，运行时解析为当前绝对路径。
/// 只识别 Images/Plugins 托管布局，外部用户路径保持原样。
/// </summary>
public static class ManagedPathHelper
{
    private const string ImagesFolderName = "Images";
    private const string PluginsFolderName = "Plugins";

    public static string? NormalizeForPersistence(string? path, string dataRoot)
    {
        TryNormalizeForPersistence(path, dataRoot, out string? normalized);
        return normalized;
    }

    public static bool TryNormalizeForPersistence(string? path, string dataRoot, out string? normalized)
    {
        normalized = path;
        if (string.IsNullOrWhiteSpace(path) || IsUri(path)) return false;
        if (TryGetManagedRelativePath(path, dataRoot, out string? relative) == false) return false;

        normalized = relative;
        return !string.Equals(path, relative, StringComparison.Ordinal);
    }

    public static string? ResolveManagedPath(string? path, string dataRoot)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || IsUri(path)) return path;
        if (TryNormalizeManagedRelativePath(path, out string? relative) == false) return path;

        try
        {
            string root = Path.GetFullPath(dataRoot);
            string full = Path.GetFullPath(Path.Combine(root,
                relative!.Replace('/', Path.DirectorySeparatorChar)));
            return IsWithinRoot(root, full) ? full : path;
        }
        catch (Exception)
        {
            return path;
        }
    }

    public static string? ResolveOrRelocateManagedPath(string? path, string dataRoot)
    {
        string? relative = NormalizeForPersistence(path, dataRoot);
        return ResolveManagedPath(relative, dataRoot);
    }

    public static BsonDocument ToStorageDocument<T>(T entity, string dataRoot)
    {
        LiteDbMapper.Initialize();
        BsonDocument document = BsonMapper.Global.ToDocument(typeof(T), entity);
        switch (entity)
        {
            case Galgame game:
                NormalizeGalgameDocument(document, dataRoot);
                WriteCharacterIds(document, game);
                break;
            case Staff:
                NormalizePlainString(document, "ImagePath", dataRoot);
                break;
            case Category:
                NormalizePlainString(document, "ImagePath", dataRoot);
                break;
            case PluginX plugin when !plugin.IsDevMode:
                NormalizePlainString(document, "Path", dataRoot);
                NormalizePlainString(document, "LogoPath", dataRoot);
                break;
        }

        return document;
    }

    public static void HydrateGalgame(Galgame game, string dataRoot)
    {
        game.ImagePath.ForceSet(ResolveOrRelocateManagedPath(game.ImagePath.Value, dataRoot));
        game.HeaderImagePath.ForceSet(ResolveOrRelocateManagedPath(game.HeaderImagePath.Value, dataRoot));
        foreach (GalgameCharacter character in game.Characters)
        {
            character.ImagePath = ResolveOrRelocateManagedPath(character.ImagePath, dataRoot) ?? character.ImagePath;
            character.PreviewImagePath = ResolveOrRelocateManagedPath(character.PreviewImagePath, dataRoot) ?? character.PreviewImagePath;
        }
    }

    public static void HydrateStaff(Staff staff, string dataRoot) =>
        staff.ImagePath = ResolveOrRelocateManagedPath(staff.ImagePath, dataRoot);

    public static void HydrateCategory(Category category, string dataRoot) =>
        category.ImagePath = ResolveOrRelocateManagedPath(category.ImagePath, dataRoot) ?? category.ImagePath;

    public static void HydratePlugin(PluginX plugin, string dataRoot)
    {
        if (plugin.IsDevMode) return;
        plugin.Path = ResolveOrRelocateManagedPath(plugin.Path, dataRoot) ?? plugin.Path;
        plugin.LogoPath = ResolveOrRelocateManagedPath(plugin.LogoPath, dataRoot);
    }

    public static string NormalizeAccountJson(string json, string dataRoot)
    {
        JObject account = JObject.Parse(json);
        if (account["Avatar"] is not { Type: JTokenType.String }) return json;

        string? avatar = account["Avatar"]!.Value<string>();
        string? normalized = NormalizeForPersistence(avatar, dataRoot);
        if (string.Equals(avatar, normalized, StringComparison.Ordinal)) return json;

        account["Avatar"] = normalized;
        return account.ToString(Formatting.None);
    }

    public static T? HydrateAccount<T>(T? account, string dataRoot)
    {
        switch (account)
        {
            case BgmAccount bgm:
                bgm.Avatar = ResolveOrRelocateManagedPath(bgm.Avatar, dataRoot) ?? string.Empty;
                break;
            case PvnAccount pvn:
                pvn.Avatar = ResolveOrRelocateManagedPath(pvn.Avatar, dataRoot);
                break;
        }

        return account;
    }

    private static bool TryGetManagedRelativePath(string path, string dataRoot, out string? relative)
    {
        relative = null;
        if (TryNormalizeManagedRelativePath(path, out string? managedRelative))
        {
            relative = managedRelative;
            return true;
        }

        if (!Path.IsPathRooted(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) ||
            path.StartsWith("//", StringComparison.Ordinal)) return false;

        try
        {
            string root = Path.GetFullPath(dataRoot);
            string full = Path.GetFullPath(path);
            if (IsWithinRoot(root, full))
            {
                string currentRelative = Path.GetRelativePath(root, full)
                    .Replace('\\', '/');
                if (TryNormalizeManagedRelativePath(currentRelative, out managedRelative))
                {
                    relative = managedRelative;
                    return true;
                }
            }
        }
        catch (Exception)
        {
            // 非法路径保守地按外部路径处理。
        }

        string normalizedPath = path.Replace('\\', '/');
        (string Marker, string Folder)[] legacyMarkers =
        [
            ($"/UserData/{ImagesFolderName}/", ImagesFolderName),
            ($"/UserData/{PluginsFolderName}/", PluginsFolderName),
            ($"/LocalState/{ImagesFolderName}/", ImagesFolderName),
            ($"/LocalState/{PluginsFolderName}/", PluginsFolderName)
        ];
        foreach ((string marker, string folder) in legacyMarkers)
        {
            int index = normalizedPath.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0 || !IsRecognizedLegacyRoot(normalizedPath, index, marker)) continue;
            string legacyRelative = folder + "/" + normalizedPath[(index + marker.Length)..];
            if (TryNormalizeManagedRelativePath(legacyRelative, out managedRelative))
            {
                relative = managedRelative;
                return true;
            }
        }

        (string Marker, string Folder)[] localAppDataMarkers =
        [
            ($"/AppData/Local/PotatoVN/{ImagesFolderName}/", ImagesFolderName),
            ($"/AppData/Local/PotatoVN/{PluginsFolderName}/", PluginsFolderName)
        ];
        if (normalizedPath.Contains("/Users/", StringComparison.OrdinalIgnoreCase))
        {
            foreach ((string marker, string folder) in localAppDataMarkers)
            {
                int index = normalizedPath.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                string legacyRelative = folder + "/" + normalizedPath[(index + marker.Length)..];
                if (TryNormalizeManagedRelativePath(legacyRelative, out managedRelative))
                {
                    relative = managedRelative;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsRecognizedLegacyRoot(string normalizedPath, int markerIndex, string marker)
    {
        string rootPath = normalizedPath[..markerIndex];
        string rootFolder = rootPath[(rootPath.LastIndexOf('/') + 1)..];
        if (marker.StartsWith("/UserData/", StringComparison.OrdinalIgnoreCase))
            return IsPotatoVnPortableFolder(rootFolder);
        return marker.StartsWith("/LocalState/", StringComparison.OrdinalIgnoreCase) &&
               IsPotatoVnMsixRoot(rootPath);
    }

    private static bool IsPotatoVnPortableFolder(string folder)
    {
        const string prefix = "PotatoVN-";
        const string suffix = "-portable";
        return folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
               folder.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
               folder.Length > prefix.Length + suffix.Length &&
               char.IsDigit(folder[prefix.Length]);
    }

    private static bool IsPotatoVnMsixRoot(string rootPath)
    {
        const string marker = "/AppData/Local/Packages/";
        int index = rootPath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return false;

        const string usersMarker = "/Users/";
        int usersIndex = rootPath[..index].IndexOf(usersMarker, StringComparison.OrdinalIgnoreCase);
        if (usersIndex < 0) return false;
        string userProfile = rootPath[(usersIndex + usersMarker.Length)..index];
        if (string.IsNullOrEmpty(userProfile) || userProfile.Contains('/')) return false;

        string packageFolder = rootPath[(index + marker.Length)..];
        if (packageFolder.Contains('/')) return false;
        return packageFolder.StartsWith("37126GoldenPotato137.PotatoVN_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNormalizeManagedRelativePath(string path, out string? relative)
    {
        relative = null;
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || IsUri(path)) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return false;

        string normalized = path.Replace('\\', '/');
        string[] segments = normalized.Split('/');
        if (segments.Length < 2 || IsManagedFolderName(segments[0]) == false) return false;

        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (string.IsNullOrEmpty(segment) || segment is "." or "..") return false;
            if (segment.EndsWith(' ') || segment.EndsWith('.')) return false;
            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            if (IsReservedName(segment)) return false;
        }

        segments[0] = string.Equals(segments[0], ImagesFolderName, StringComparison.OrdinalIgnoreCase)
            ? ImagesFolderName
            : PluginsFolderName;
        relative = string.Join('/', segments);
        return true;
    }

    private static bool IsManagedFolderName(string value) =>
        string.Equals(value, ImagesFolderName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, PluginsFolderName, StringComparison.OrdinalIgnoreCase);

    private static bool IsReservedName(string segment)
    {
        int dot = segment.IndexOf('.');
        string stem = dot >= 0 ? segment[..dot] : segment;
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
               (stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                 stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                stem[3] is >= '1' and <= '9');
    }

    private static bool IsWithinRoot(string root, string fullPath)
    {
        string relative = Path.GetRelativePath(root, fullPath);
        return relative != "." && relative != ".." &&
               !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }

    private static bool IsUri(string path) => path.Contains("://", StringComparison.Ordinal);

    private static void NormalizeGalgameDocument(BsonDocument document, string dataRoot)
    {
        NormalizeNestedValue(document, "ImagePath", dataRoot);
        NormalizeNestedValue(document, "HeaderImagePath", dataRoot);
        if (document.TryGetValue("Characters", out BsonValue? characters) == false ||
            characters is not { IsArray: true }) return;

        foreach (BsonValue item in characters.AsArray)
        {
            if (item is not { IsDocument: true }) continue;
            BsonDocument character = item.AsDocument;
            NormalizePlainString(character, "ImagePath", dataRoot);
            NormalizePlainString(character, "PreviewImagePath", dataRoot);
        }
    }

    private static void WriteCharacterIds(BsonDocument document, Galgame game)
    {
        if (document.TryGetValue("Characters", out BsonValue? characters) == false ||
            characters is not { IsArray: true }) return;

        BsonArray documents = characters.AsArray;
        for (var i = 0; i < documents.Count && i < game.Characters.Count; i++)
        {
            if (documents[i] is not { IsDocument: true }) continue;
            string?[] ids = game.Characters[i].Ids ?? new string?[Galgame.PhraserNumber];
            documents[i].AsDocument["Ids"] = BsonMapper.Global.Serialize(ids);
        }
    }

    private static void NormalizeNestedValue(BsonDocument document, string fieldName, string dataRoot)
    {
        if (document.TryGetValue(fieldName, out BsonValue? raw) == false ||
            raw is not { IsDocument: true }) return;
        BsonDocument nested = raw.AsDocument;
        if (nested.TryGetValue("Value", out BsonValue? value) == false || value is not { IsString: true }) return;

        string? normalized = NormalizeForPersistence(value.AsString, dataRoot);
        if (string.Equals(value.AsString, normalized, StringComparison.Ordinal)) return;
        nested["Value"] = normalized;
        document[fieldName] = nested;
    }

    private static void NormalizePlainString(BsonDocument document, string fieldName, string dataRoot)
    {
        if (document.TryGetValue(fieldName, out BsonValue? raw) == false || raw is not { IsString: true }) return;
        string? normalized = NormalizeForPersistence(raw.AsString, dataRoot);
        if (string.Equals(raw.AsString, normalized, StringComparison.Ordinal)) return;
        document[fieldName] = normalized;
    }
}
