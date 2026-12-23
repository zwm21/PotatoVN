using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class SearchTextCacheTest
{
    [Test]
    public void Cache_IsBoundedAndCanBeCleared()
    {
        SearchTextCache cache = SearchTextCache.Instance;
        cache.Clear();
        for (var i = 0; i < SearchTextCache.Capacity + 128; i++)
            cache.GetContainNormalized($"value-{i}");

        Assert.That(cache.Count, Is.EqualTo(SearchTextCache.Capacity));
        cache.Clear();
        Assert.That(cache.Count, Is.Zero);
    }

    [Test]
    public void Normalization_PreservesContainAndCompareRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That("A_B-C".CompareX("abc"), Is.Zero);
            Assert.That("Hello World".ContainX("helloworld"), Is.True);
            Assert.That("标签".ContainX("bq"), Is.True);
            Assert.That("标签".ContainX("biaoqian"), Is.True);
            Assert.That("ゆずソフト".ContainX("yuzusofuto"), Is.True);
            Assert.That("标签".ContainX("missing"), Is.False);
        });
    }
}
