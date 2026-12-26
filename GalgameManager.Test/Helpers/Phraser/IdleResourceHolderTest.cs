using GalgameManager.Helpers.Phrase;

namespace GalgameManager.Test.Helpers.Phraser;

[TestFixture]
public class IdleResourceHolderTest
{
    private sealed class FakeResource : IDisposable
    {
        private int _disposeCount;
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public void Dispose() => Interlocked.Increment(ref _disposeCount);
    }

    [Test]
    public async Task AcquireRelease_UsesRefCountAndUnloadsOnlyWhenIdle()
    {
        List<FakeResource> created = [];
        IdleResourceHolder<FakeResource> holder = new(() =>
        {
            FakeResource resource = new();
            created.Add(resource);
            return resource;
        }, TimeSpan.FromMilliseconds(10));

        FakeResource? first = holder.Acquire();
        FakeResource? second = holder.Acquire();
        Assert.Multiple(() =>
        {
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.SameAs(first));
            Assert.That(created, Has.Count.EqualTo(1));
        });

        await Task.Delay(150);
        Assert.That(first!.DisposeCount, Is.EqualTo(0));

        holder.Release();
        await Task.Delay(150);
        Assert.That(first.DisposeCount, Is.EqualTo(0));

        holder.Release();
        await WaitUntilAsync(() => first.DisposeCount == 1);
        Assert.That(first.DisposeCount, Is.EqualTo(1));

        FakeResource? reacquired = holder.Acquire();
        Assert.Multiple(() =>
        {
            Assert.That(reacquired, Is.Not.Null);
            Assert.That(reacquired, Is.Not.SameAs(first));
            Assert.That(created, Has.Count.EqualTo(2));
        });
        holder.Release();
        await WaitUntilAsync(() => reacquired!.DisposeCount == 1);
    }

    [Test]
    public async Task AcquireDuringIdleWindow_ReusesResourceBeforeUnload()
    {
        List<FakeResource> created = [];
        IdleResourceHolder<FakeResource> holder = new(() =>
        {
            FakeResource resource = new();
            created.Add(resource);
            return resource;
        }, TimeSpan.FromMilliseconds(80));

        FakeResource? first = holder.Acquire();
        holder.Release();
        await Task.Delay(20);
        FakeResource? second = holder.Acquire();
        Assert.Multiple(() =>
        {
            Assert.That(second, Is.SameAs(first));
            Assert.That(created, Has.Count.EqualTo(1));
        });
        await Task.Delay(120);
        Assert.That(first!.DisposeCount, Is.EqualTo(0));
        holder.Release();
        await WaitUntilAsync(() => first.DisposeCount == 1);
    }

    [Test]
    public void Acquire_FactoryReturnsNull_ReturnsNull()
    {
        IdleResourceHolder<FakeResource> holder = new(() => null, TimeSpan.FromMilliseconds(10));
        Assert.That(holder.Acquire(), Is.Null);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail("Timed out waiting for resource disposal");
            await Task.Delay(10);
        }
    }
}
