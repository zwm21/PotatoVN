namespace GalgameManager.Helpers;

public readonly record struct ExternalCacheStats(int FileCount, long TotalBytes);

internal static class ExternalCacheManager
{
    public static ExternalCacheStats GetCoverCacheStats() =>
        ExternalCoverCache.GetCacheStats(ExternalCoverCache.GetDefaultCacheFolder());

    public static ExternalCacheStats GetPersonWorksCacheStats() =>
        ExternalPersonWorksCache.GetCacheStats(ExternalPersonWorksCache.GetDefaultCacheFolder());

    public static ExternalCacheStats ClearAll()
    {
        ExternalCacheStats covers = ExternalCoverCache.ClearCache(ExternalCoverCache.GetDefaultCacheFolder());
        ExternalCacheStats works = ExternalPersonWorksCache.ClearCache(ExternalPersonWorksCache.GetDefaultCacheFolder());
        ExternalWorkCoverLoader.ClearMemoryCache();
        return new ExternalCacheStats(covers.FileCount + works.FileCount, covers.TotalBytes + works.TotalBytes);
    }

    internal static ExternalCacheStats GetCacheStats(string cacheFolder, Func<string, bool> isCacheFile)
    {
        if (string.IsNullOrWhiteSpace(cacheFolder)) return default;
        try
        {
            if (!Directory.Exists(cacheFolder)) return default;
            int fileCount = 0;
            long totalBytes = 0;
            foreach (string file in Directory.EnumerateFiles(cacheFolder))
            {
                if (!isCacheFile(Path.GetFileName(file))) continue;
                try
                {
                    FileInfo info = new(file);
                    if (!info.Exists) continue;
                    fileCount++;
                    totalBytes += info.Length;
                }
                catch
                {
                    // Ignore files that disappear or become unreadable while counting.
                }
            }
            return new ExternalCacheStats(fileCount, totalBytes);
        }
        catch
        {
            return default;
        }
    }

    internal static ExternalCacheStats ClearCache(string cacheFolder, Func<string, bool> isCacheFile)
    {
        if (string.IsNullOrWhiteSpace(cacheFolder)) return default;
        string fullPath;
        try
        {
            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheFolder));
        }
        catch
        {
            return default;
        }
        if (IsProtectedRoot(fullPath) || !Directory.Exists(fullPath)) return default;

        int fileCount = 0;
        long totalBytes = 0;
        try
        {
            // Only delete matching files directly in the cache folder; never recurse.
            foreach (string file in Directory.EnumerateFiles(fullPath))
            {
                if (!isCacheFile(Path.GetFileName(file))) continue;
                try
                {
                    FileInfo info = new(file);
                    long length = info.Length;
                    if (info.IsReadOnly) info.IsReadOnly = false;
                    info.Delete();
                    fileCount++;
                    totalBytes += length;
                }
                catch
                {
                    // Best-effort cleanup; leave locked files for the next attempt.
                }
            }
        }
        catch
        {
            // Ignore unreadable cache folders; the caller refreshes stats afterwards.
        }
        return new ExternalCacheStats(fileCount, totalBytes);
    }

    private static bool IsProtectedRoot(string fullPath)
    {
        string? root = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(fullPath, Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
            return true;
        string localData = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppStoragePaths.LocalDataPath));
        return string.Equals(fullPath, localData, StringComparison.OrdinalIgnoreCase);
    }
}
