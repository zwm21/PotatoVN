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

    public ImagePathBitmapCache(int capacity, Func<bool>? isOnUiThread = null)
    {
        _cache = new LruCache<ImagePathCacheKey, BitmapImage>(capacity);
        _isOnUiThread = isOnUiThread ?? HasUiThreadAccess;
    }

    public BitmapImage GetOrCreate(string path, int? decodeWidth, int? decodeHeight, bool cacheLocal)
    {
        ImagePathSourceKind source = ClassifySource(path);
        long? lastWriteTicks = source switch
        {
            ImagePathSourceKind.StaticResource => 0,
            ImagePathSourceKind.LocalFile => TryGetLastWriteTicks(GetLocalPath(path)),
            _ => null,
        };
        bool useCache = _isOnUiThread() && (source == ImagePathSourceKind.StaticResource ||
                         (source == ImagePathSourceKind.LocalFile && cacheLocal && lastWriteTicks.HasValue));
        ImagePathCacheKey key = default;
        if (useCache)
        {
            key = new ImagePathCacheKey(path, lastWriteTicks ?? 0, decodeWidth ?? 0, decodeHeight ?? 0);
            if (_cache.TryGet(key, out BitmapImage? cached)) return cached;
        }

        BitmapImage created = CreateBitmap(path, decodeWidth, decodeHeight);
        if (useCache) _cache.Add(key, created);
        return created;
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
