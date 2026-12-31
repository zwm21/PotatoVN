using System.Collections.Concurrent;
using GalgameManager.Helpers.API.Bgm;
using Newtonsoft.Json;

namespace GalgameManager.Helpers;

internal enum ExternalPersonWorksKind
{
    Staff,
    Company,
}

internal sealed class CachedPersonWorks
{
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public List<PersonCharacterDto> Characters { get; set; } = [];
    public List<PersonSubjectDto> Subjects { get; set; } = [];
}

internal static class ExternalPersonWorksCache
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);

    private static readonly ConcurrentDictionary<(string Folder, ExternalPersonWorksKind Kind, int PersonId), CachedPersonWorks>
        MemoryCache = new();

    public static string GetDefaultCacheFolder() =>
        Path.Combine(AppStoragePaths.LocalDataPath, "Cache", "BgmPersonWorks");

    public static ExternalCacheStats GetCacheStats(string cacheFolder) =>
        ExternalCacheManager.GetCacheStats(cacheFolder, IsCacheFileName);

    public static ExternalCacheStats ClearCache(string cacheFolder)
    {
        ExternalCacheStats cleared = ExternalCacheManager.ClearCache(cacheFolder, IsCacheFileName);
        ClearMemoryCache(cacheFolder);
        return cleared;
    }

    private static bool IsCacheFileName(string fileName)
    {
        bool hasPersonWorksPrefix =
            fileName.StartsWith("staff_", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith("company_", StringComparison.OrdinalIgnoreCase);
        if (!hasPersonWorksPrefix) return false;
        return fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFresh(CachedPersonWorks entry, TimeSpan? ttl = null, DateTimeOffset? nowUtc = null)
    {
        if (entry.UpdatedAtUtc == default) return false;
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        if (entry.UpdatedAtUtc > now + TimeSpan.FromMinutes(5)) return false;
        return now - entry.UpdatedAtUtc < (ttl ?? DefaultTtl);
    }

    public static CachedPersonWorks? TryGet(string cacheFolder, ExternalPersonWorksKind kind, int personId)
    {
        if (personId <= 0 || string.IsNullOrWhiteSpace(cacheFolder)) return null;
        var key = BuildKey(cacheFolder, kind, personId);
        if (MemoryCache.TryGetValue(key, out CachedPersonWorks? cached))
            return cached;

        string filePath = GetCacheFilePath(cacheFolder, kind, personId);
        try
        {
            if (!File.Exists(filePath)) return null;
            string json = File.ReadAllText(filePath);
            CachedPersonWorks? loaded = JsonConvert.DeserializeObject<CachedPersonWorks>(json);
            if (loaded is null || loaded.UpdatedAtUtc == default) return null;
            loaded.Characters ??= [];
            loaded.Subjects ??= [];
            MemoryCache[key] = loaded;
            return loaded;
        }
        catch
        {
            return null;
        }
    }

    public static void Save(
        string cacheFolder,
        ExternalPersonWorksKind kind,
        int personId,
        IEnumerable<PersonCharacterDto> characters,
        IEnumerable<PersonSubjectDto> subjects,
        DateTimeOffset? updatedAtUtc = null)
    {
        if (personId <= 0 || string.IsNullOrWhiteSpace(cacheFolder)) return;

        CachedPersonWorks entry = new()
        {
            UpdatedAtUtc = updatedAtUtc ?? DateTimeOffset.UtcNow,
            Characters = characters.ToList(),
            Subjects = subjects.ToList(),
        };
        MemoryCache[BuildKey(cacheFolder, kind, personId)] = entry;

        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(cacheFolder);
            string finalPath = GetCacheFilePath(cacheFolder, kind, personId);
            tempPath = Path.Combine(cacheFolder, $"{Path.GetFileName(finalPath)}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(tempPath, JsonConvert.SerializeObject(entry));
            // Atomic replace avoids leaving a truncated cache file if the app exits mid-write.
            File.Move(tempPath, finalPath, overwrite: true);
            tempPath = null;
        }
        catch
        {
            // Best-effort disk persistence; memory cache still keeps this session usable.
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    internal static void ClearMemoryCache(string? cacheFolder = null)
    {
        if (string.IsNullOrWhiteSpace(cacheFolder))
        {
            MemoryCache.Clear();
            return;
        }

        string normalized = NormalizeFolder(cacheFolder);
        foreach (var key in MemoryCache.Keys)
        {
            if (string.Equals(key.Folder, normalized, StringComparison.Ordinal))
                MemoryCache.TryRemove(key, out _);
        }
    }

    internal static string GetCacheFilePath(string cacheFolder, ExternalPersonWorksKind kind, int personId)
    {
        string prefix = kind == ExternalPersonWorksKind.Staff ? "staff" : "company";
        return Path.Combine(cacheFolder, $"{prefix}_{personId}.json");
    }

    private static (string Folder, ExternalPersonWorksKind Kind, int PersonId) BuildKey(
        string cacheFolder, ExternalPersonWorksKind kind, int personId) =>
        (NormalizeFolder(cacheFolder), kind, personId);

    private static string NormalizeFolder(string cacheFolder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheFolder));
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }
}
