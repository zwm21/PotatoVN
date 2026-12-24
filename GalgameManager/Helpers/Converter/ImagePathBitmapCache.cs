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
    public static ImagePathBitmapCache Instance { get; } = new(128);

    private readonly LruCache<ImagePathCacheKey, BitmapImage> _cache;
    private readonly Func<bool> _isOnUiThread;
    private readonly Func<string, long?> _getLastWriteTicks;

    public ImagePathBitmapCache(int capacity, Func<bool>? isOnUiThread = null,
        Func<string, long?>? getLastWriteTicks = null)
    {
        _cache = new LruCache<ImagePathCacheKey, BitmapImage>(capacity);
        _isOnUiThread = isOnUiThread ?? HasUiThreadAccess;
        _getLastWriteTicks = getLastWriteTicks ?? TryGetLastWriteTicks;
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
        ImagePathSourceKind source = ClassifySource(path);
        bool onUiThread = _isOnUiThread();
        long? lastWriteTicks = null;
        if (source == ImagePathSourceKind.StaticResource)
            lastWriteTicks = 0;
        else if (onUiThread && source == ImagePathSourceKind.LocalFile && cacheLocal)
            lastWriteTicks = _getLastWriteTicks(GetLocalPath(path));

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

    private static BitmapImage CreateBitmap(string path, int? decodeWidth, int? decodeHeight)
    {
        BitmapImage bitmap = new(new Uri(path, UriKind.RelativeOrAbsolute));
        if (decodeWidth is > 0) bitmap.DecodePixelWidth = decodeWidth.Value;
        if (decodeHeight is > 0) bitmap.DecodePixelHeight = decodeHeight.Value;
        if (decodeWidth is > 0 || decodeHeight is > 0) bitmap.DecodePixelType = DecodePixelType.Logical;
        return bitmap;
    }

    internal static ImagePathSourceKind ClassifySource(string path)
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out Uri? uri)) return ImagePathSourceKind.LocalFile;
        if (uri.IsFile) return ImagePathSourceKind.LocalFile;
        return uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase) ||
               uri.Scheme.Equals("ms-resource", StringComparison.OrdinalIgnoreCase)
            ? ImagePathSourceKind.StaticResource
            : ImagePathSourceKind.Remote;
    }

    private static string GetLocalPath(string path) =>
        Uri.TryCreate(path, UriKind.Absolute, out Uri? uri) && uri.IsFile ? uri.LocalPath : path;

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
