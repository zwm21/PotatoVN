using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class LruCacheTest
{
    [Test]
    public void TryGet_UpdatesRecencyAndEvictsLeastRecentlyUsed()
    {
        LruCache<string, int> cache = new(2);
        cache.Add("a", 1);
        cache.Add("b", 2);

        Assert.That(cache.TryGet("a", out int value), Is.True);
        Assert.That(value, Is.EqualTo(1));
        cache.Add("c", 3);

        Assert.Multiple(() =>
        {
            Assert.That(cache.TryGet("a", out _), Is.True);
            Assert.That(cache.TryGet("b", out _), Is.False);
            Assert.That(cache.TryGet("c", out _), Is.True);
            Assert.That(cache.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void Add_ExistingKeyUpdatesValueAndRecency()
    {
        LruCache<string, int> cache = new(2);
        cache.Add("a", 1);
        cache.Add("b", 2);
        cache.Add("a", 10);
        cache.Add("c", 3);

        Assert.Multiple(() =>
        {
            Assert.That(cache.TryGet("a", out int value), Is.True);
            Assert.That(value, Is.EqualTo(10));
            Assert.That(cache.TryGet("b", out _), Is.False);
            Assert.That(cache.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void Remove_DeletesEntryAndAllowsReinsertion()
    {
        LruCache<string, int> cache = new(2);
        cache.Add("a", 1);
        cache.Add("b", 2);

        Assert.That(cache.Remove("a"), Is.True);
        Assert.That(cache.Remove("a"), Is.False);
        cache.Add("c", 3);

        Assert.Multiple(() =>
        {
            Assert.That(cache.TryGet("a", out _), Is.False);
            Assert.That(cache.TryGet("b", out _), Is.True);
            Assert.That(cache.TryGet("c", out _), Is.True);
            Assert.That(cache.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void Constructor_RejectsNonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LruCache<string, int>(0));
    }
}
