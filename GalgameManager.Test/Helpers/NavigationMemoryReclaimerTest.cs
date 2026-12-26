using GalgameManager.Helpers;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class NavigationMemoryReclaimerTest
{
    [TestCase(true, NavigationCacheMode.Disabled, true)]
    [TestCase(true, NavigationCacheMode.Enabled, false)]
    [TestCase(true, NavigationCacheMode.Required, false)]
    [TestCase(false, NavigationCacheMode.Disabled, false)]
    public void ShouldSchedule_OnlyForNonCachedPageWhenEnabled(bool memoryImprove, NavigationCacheMode mode,
        bool expected)
    {
        Assert.That(NavigationMemoryReclaimer.ShouldSchedule(memoryImprove, mode), Is.EqualTo(expected));
    }

    [Test]
    public async Task Schedule_RapidNavigations_DebouncesToSingleCollection()
    {
        var count = 0;
        using NavigationMemoryReclaimer reclaimer = new(TimeSpan.FromMilliseconds(100),
            () => Interlocked.Increment(ref count));

        Task first = reclaimer.Schedule();
        await Task.Delay(20);
        Task second = reclaimer.Schedule();
        await Task.Delay(20);
        Task third = reclaimer.Schedule();
        await Task.WhenAll(first, second, third);

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public async Task Cancel_PreventsPendingCollection()
    {
        var count = 0;
        using NavigationMemoryReclaimer reclaimer = new(TimeSpan.FromMilliseconds(100),
            () => Interlocked.Increment(ref count));

        Task pending = reclaimer.Schedule();
        reclaimer.Cancel();
        await pending;
        await Task.Delay(150);

        Assert.That(count, Is.Zero);
    }
}
