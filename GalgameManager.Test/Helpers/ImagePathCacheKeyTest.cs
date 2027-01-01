using GalgameManager.Helpers.Converter;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ImagePathCacheKeyTest
{
    [TestCase("ms-appx:///Assets/WindowIcon.ico", ImagePathSourceKind.StaticResource)]
    [TestCase("ms-resource:///Assets/WindowIcon.ico", ImagePathSourceKind.StaticResource)]
    [TestCase("file:///C:/images/a.png", ImagePathSourceKind.LocalFile)]
    [TestCase("C:\\images\\a.png", ImagePathSourceKind.LocalFile)]
    [TestCase("images/a.png", ImagePathSourceKind.LocalFile)]
    [TestCase("http://example.com/a.png", ImagePathSourceKind.Remote)]
    [TestCase("https://example.com/a.png", ImagePathSourceKind.Remote)]
    [TestCase("data:image/png;base64,AA==", ImagePathSourceKind.Remote)]
    public void ClassifySource_OnlyAllowsStaticAndLocalCaching(string path, object expected)
    {
        Assert.That(ImagePathBitmapCache.ClassifySource(path), Is.EqualTo((ImagePathSourceKind)expected));
    }

    [Test]
    public void CacheKey_DistinguishesPathMtimeAndDecodeSize()
    {
        ImagePathCacheKey baseline = new("C:\\images\\a.png", 100, 300, 0);

        Assert.Multiple(() =>
        {
            Assert.That(baseline, Is.EqualTo(new ImagePathCacheKey("C:\\images\\a.png", 100, 300, 0)));
            Assert.That(baseline, Is.Not.EqualTo(new ImagePathCacheKey("C:\\images\\b.png", 100, 300, 0)));
            Assert.That(baseline, Is.Not.EqualTo(new ImagePathCacheKey("C:\\images\\a.png", 101, 300, 0)));
            Assert.That(baseline, Is.Not.EqualTo(new ImagePathCacheKey("C:\\images\\a.png", 100, 600, 0)));
            Assert.That(baseline, Is.Not.EqualTo(new ImagePathCacheKey("C:\\images\\a.png", 100, 300, 300)));
        });
    }

    [Test]
    public void TryGetCacheKey_LocalFileWithoutCacheLocal_DoesNotReadTimestamp()
    {
        var timestampReads = 0;
        ImagePathBitmapCache cache = new(4, () => true, _ =>
        {
            timestampReads++;
            return 123;
        });

        Assert.Multiple(() =>
        {
            Assert.That(cache.TryGetCacheKey("C:\\images\\a.png", 300, 0, cacheLocal: false, out _), Is.False);
            Assert.That(timestampReads, Is.Zero);
        });
    }

    [Test]
    public void TryGetCacheKey_OffUiThread_DoesNotReadTimestamp()
    {
        var timestampReads = 0;
        ImagePathBitmapCache cache = new(4, () => false, _ =>
        {
            timestampReads++;
            return 123;
        });

        Assert.Multiple(() =>
        {
            Assert.That(cache.TryGetCacheKey("C:\\images\\a.png", 300, 0, cacheLocal: true, out _), Is.False);
            Assert.That(timestampReads, Is.Zero);
        });
    }

    [Test]
    public void TryGetCacheKey_UiLocalCached_UsesTimestampInKey()
    {
        var timestampReads = 0;
        string? requestedPath = null;
        ImagePathBitmapCache cache = new(4, () => true, path =>
        {
            timestampReads++;
            requestedPath = path;
            return 123;
        });

        bool useCache = cache.TryGetCacheKey("file:///C:/images/a.png", 300, 100, cacheLocal: true,
            out ImagePathCacheKey key);

        Assert.Multiple(() =>
        {
            Assert.That(useCache, Is.True);
            Assert.That(timestampReads, Is.EqualTo(1));
            Assert.That(requestedPath, Is.EqualTo("C:\\images\\a.png"));
            Assert.That(key, Is.EqualTo(new ImagePathCacheKey("file:///C:/images/a.png", 123, 300, 100)));
        });
    }

    [Test]
    public void TryGetCacheKey_StaticResourceAndRemote_DoNotReadTimestamp()
    {
        var timestampReads = 0;
        ImagePathBitmapCache cache = new(4, () => true, _ =>
        {
            timestampReads++;
            return 123;
        });

        bool staticCached = cache.TryGetCacheKey("ms-appx:///Assets/WindowIcon.ico", null, null,
            cacheLocal: false, out ImagePathCacheKey staticKey);
        bool remoteCached = cache.TryGetCacheKey("https://example.com/a.png", 300, 0, cacheLocal: true, out _);

        Assert.Multiple(() =>
        {
            Assert.That(staticCached, Is.True);
            Assert.That(staticKey, Is.EqualTo(new ImagePathCacheKey("ms-appx:///Assets/WindowIcon.ico", 0, 0, 0)));
            Assert.That(remoteCached, Is.False);
            Assert.That(timestampReads, Is.Zero);
        });
    }

    [Test]
    public void TryGetCacheKey_LocalFileMissingTimestamp_IsNotCached()
    {
        ImagePathBitmapCache cache = new(4, () => true, _ => null);

        Assert.That(cache.TryGetCacheKey("C:\\images\\missing.png", 300, 0, cacheLocal: true, out _), Is.False);
    }

    [Test]
    public void TryGetCacheKey_TimestampChange_ProducesDifferentKey()
    {
        long now = 0;
        long ticks = 100;
        ImagePathBitmapCache cache = new(4, () => true, _ => ticks, () => now);

        bool firstCached = cache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true,
            out ImagePathCacheKey firstKey);
        ticks = 200;
        now = 2000;
        bool secondCached = cache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true,
            out ImagePathCacheKey secondKey);

        Assert.Multiple(() =>
        {
            Assert.That(firstCached, Is.True);
            Assert.That(secondCached, Is.True);
            Assert.That(secondKey, Is.Not.EqualTo(firstKey));
        });
    }

    [Test]
    public void TryGetCacheKey_WithinTimestampTtl_ReadsStatOnce()
    {
        long now = 0;
        var statCount = 0;
        ImagePathBitmapCache cache = new(4, () => true, _ =>
        {
            statCount++;
            return 123;
        }, () => now);

        for (var i = 0; i < 5; i++)
            Assert.That(cache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true, out _), Is.True);

        Assert.That(statCount, Is.EqualTo(1));
    }

    [Test]
    public void TryGetCacheKey_AfterTimestampTtlExpires_ReadsStatAgain()
    {
        long now = 0;
        long ticks = 100;
        var statCount = 0;
        ImagePathBitmapCache cache = new(4, () => true, _ =>
        {
            statCount++;
            return ticks;
        }, () => now);

        cache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true, out ImagePathCacheKey firstKey);
        now = 1999;
        cache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true, out _);
        Assert.That(statCount, Is.EqualTo(1));

        now = 2000;
        ticks = 200;
        cache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true, out ImagePathCacheKey thirdKey);

        Assert.Multiple(() =>
        {
            Assert.That(statCount, Is.EqualTo(2));
            Assert.That(thirdKey.LastWriteTicks, Is.EqualTo(200));
            Assert.That(thirdKey, Is.Not.EqualTo(firstKey));
        });
    }

    [Test]
    public void InvalidatePath_ForcesImmediateStatRefresh()
    {
        long now = 0;
        long ticks = 100;
        var statCount = 0;
        ImagePathBitmapCache cache = new(4, () => true, _ =>
        {
            statCount++;
            return ticks;
        }, () => now);

        cache.TryGetCacheKey("file:///C:/images/a.png", 400, 0, cacheLocal: true, out ImagePathCacheKey firstKey);
        ticks = 200;
        cache.InvalidatePath("C:\\images\\a.png");
        cache.TryGetCacheKey("file:///C:/images/a.png", 400, 0, cacheLocal: true, out ImagePathCacheKey secondKey);

        Assert.Multiple(() =>
        {
            Assert.That(statCount, Is.EqualTo(2));
            Assert.That(secondKey, Is.Not.EqualTo(firstKey));
        });
    }

    [Test]
    public void TryGetCacheKey_NonCachedOrOffUi_DoesNotTouchTimestampCache()
    {
        long now = 0;
        var statCount = 0;
        Func<string, long?> getTicks = _ =>
        {
            statCount++;
            return 123;
        };
        ImagePathBitmapCache uiCache = new(4, () => true, getTicks, () => now);
        ImagePathBitmapCache offUiCache = new(4, () => false, getTicks, () => now);

        Assert.Multiple(() =>
        {
            Assert.That(uiCache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: false, out _), Is.False);
            Assert.That(offUiCache.TryGetCacheKey("C:\\images\\a.png", 400, 0, cacheLocal: true, out _), Is.False);
            Assert.That(statCount, Is.Zero);
        });
    }

    [Test]
    public void Trim_ClearsTimestampCacheSoNextLookupRefreshesStat()
    {
        long now = 0;
        long ticks = 100;
        var statCount = 0;
        ImagePathBitmapCache cache = new(4, () => true, _ =>
        {
            statCount++;
            return ticks;
        }, () => now);

        cache.TryGetCacheKey("C:\\images\\a.png", 220, 0, cacheLocal: true, out ImagePathCacheKey firstKey);
        ticks = 200;
        cache.Trim();
        cache.TryGetCacheKey("C:\\images\\a.png", 220, 0, cacheLocal: true, out ImagePathCacheKey secondKey);

        Assert.Multiple(() =>
        {
            Assert.That(statCount, Is.EqualTo(2));
            Assert.That(secondKey, Is.Not.EqualTo(firstKey));
        });
    }
}
