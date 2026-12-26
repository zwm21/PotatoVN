using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GalgameManager.Helpers.Converter;

internal readonly record struct ImagePathCacheKey(
    string ResolvedPath,
    long LastWriteTicks,
    int DecodePixelWidth,
    int DecodePixelHeight);

internal enum ImagePathSourceKind
{
    LocalFile,
    StaticResource,
    Remote,
}

internal sealed class ImagePathBitmapCache
{
    private const int TimestampCacheCapacity = 256;
    private static readonly TimeSpan DefaultTimestampTtl = TimeSpan.FromSeconds(2);

    public static ImagePathBitmapCache Instance { get; } = new(128);

    private readonly LruCache<ImagePathCacheKey, BitmapImage> _cache;
    private readonly LruCache<string, TimestampCacheEntry> _timestampCache = new(TimestampCacheCapacity);
    private readonly object _timestampLock = new();
    private readonly Func<bool> _isOnUiThread;
    private readonly Func<string, long?> _getLastWriteTicks;
    private readonly Func<long> _clock;
    private readonly long _timestampTtlMs;

    public ImagePathBitmapCache(int capacity, Func<bool>? isOnUiThread = null,
        Func<string, long?>? getLastWriteTicks = null, Func<long>? clock = null,
        TimeSpan? timestampTtl = null)
    {
        _cache = new LruCache<ImagePathCacheKey, BitmapImage>(capacity);
        _isOnUiThread = isOnUiThread ?? HasUiThreadAccess;
        _getLastWriteTicks = getLastWriteTicks ?? TryGetLastWriteTicks;
        _clock = clock ?? (() => Environment.TickCount64);
        _timestampTtlMs = Math.Max(0, (long)(timestampTtl ?? DefaultTimestampTtl).TotalMilliseconds);
    }

    public BitmapImage GetOrCreate(string path, int? decodeWidth, int? decodeHeight, bool cacheLocal)
    {
        bool useCache = TryGetCacheKey(path, decodeWidth, decodeHeight, cacheLocal, out ImagePathCacheKey key);
        if (useCache && _cache.TryGet(key, out BitmapImage? cached)) return cached;

        BitmapImage created = CreateBitmap(path, decodeWidth, decodeHeight);
        if (useCache) _cache.Add(key, created);
        return created;
    }

    internal bool TryGetCacheKey(string path, int? decodeWidth, int? decodeHeight, bool cacheLocal,
        out ImagePathCacheKey key)
    {
        PathClassification classification = ClassifyPath(path);
        ImagePathSourceKind source = classification.Kind;
        bool onUiThread = _isOnUiThread();
        long? lastWriteTicks = null;
        if (source == ImagePathSourceKind.StaticResource)
            lastWriteTicks = 0;
        else if (onUiThread && source == ImagePathSourceKind.LocalFile && cacheLocal)
            lastWriteTicks = GetLastWriteTicksCached(classification.LocalPath);

        bool useCache = onUiThread && (source == ImagePathSourceKind.StaticResource ||
                         (source == ImagePathSourceKind.LocalFile && cacheLocal && lastWriteTicks.HasValue));
        if (!useCache)
        {
            key = default;
            return false;
        }

        key = new ImagePathCacheKey(path, lastWriteTicks ?? 0, decodeWidth ?? 0, decodeHeight ?? 0);
        return true;
    }

    public void InvalidatePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        string localPath = ClassifyPath(path).LocalPath;
        lock (_timestampLock)
        {
            _timestampCache.Remove(localPath);
            if (!string.Equals(localPath, path, StringComparison.Ordinal))
                _timestampCache.Remove(path);
        }
    }

    private long? GetLastWriteTicksCached(string localPath)
    {
        long now = _clock();
        lock (_timestampLock)
        {
            if (_timestampCache.TryGetNoTouch(localPath, out TimestampCacheEntry entry) &&
                now - entry.TimestampMs < _timestampTtlMs)
            {
                _timestampCache.Touch(localPath);
                return entry.LastWriteTicks;
            }
        }

        long? ticks = _getLastWriteTicks(localPath);
        lock (_timestampLock)
        {
            _timestampCache.Add(localPath, new TimestampCacheEntry(ticks, now));
        }
        return ticks;
    }

    private static BitmapImage CreateBitmap(string path, int? decodeWidth, int? decodeHeight)
    {
        BitmapImage bitmap = new(new Uri(path, UriKind.RelativeOrAbsolute));
        if (decodeWidth is > 0) bitmap.DecodePixelWidth = decodeWidth.Value;
        if (decodeHeight is > 0) bitmap.DecodePixelHeight = decodeHeight.Value;
        if (decodeWidth is > 0 || decodeHeight is > 0) bitmap.DecodePixelType = DecodePixelType.Logical;
        return bitmap;
    }

    internal static ImagePathSourceKind ClassifySource(string path) => ClassifyPath(path).Kind;

    private static PathClassification ClassifyPath(string path)
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out Uri? uri))
            return new PathClassification(ImagePathSourceKind.LocalFile, path);
        if (uri.IsFile)
            return new PathClassification(ImagePathSourceKind.LocalFile, uri.LocalPath);
        ImagePathSourceKind kind = uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase) ||
                                   uri.Scheme.Equals("ms-resource", StringComparison.OrdinalIgnoreCase)
            ? ImagePathSourceKind.StaticResource
            : ImagePathSourceKind.Remote;
        return new PathClassification(kind, path);
    }

    private readonly record struct PathClassification(ImagePathSourceKind Kind, string LocalPath);

    private readonly record struct TimestampCacheEntry(long? LastWriteTicks, long TimestampMs);

    private static long? TryGetLastWriteTicks(string path)
    {
        try
        {
            FileInfo info = new(path);
            return info.Exists ? info.LastWriteTimeUtc.Ticks : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool HasUiThreadAccess()
    {
        try
        {
            return DispatcherQueue.GetForCurrentThread() is { HasThreadAccess: true };
        }
        catch (Exception)
        {
            return false;
        }
    }
}
