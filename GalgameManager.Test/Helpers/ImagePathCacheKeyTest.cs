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
}
