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

    [Test]
    public async Task TrayMemoryReclaimer_ExecutesUiTrimThenBackgroundReclaim()
    {
        List<string> steps = [];
        using TrayMemoryReclaimer reclaimer = new(
            TimeSpan.FromMilliseconds(40),
            _ =>
            {
                steps.Add("ui");
                return Task.FromResult(true);
            },
            () => steps.Add("bg"));

        await reclaimer.Schedule();

        Assert.That(steps, Is.EqualTo(new[] { "ui", "bg" }));
    }

    [Test]
    public async Task TrayMemoryReclaimer_SkipsBackgroundWhenUiTrimReturnsFalse()
    {
        var bgCalled = false;
        using TrayMemoryReclaimer reclaimer = new(
            TimeSpan.FromMilliseconds(30),
            _ => Task.FromResult(false),
            () => bgCalled = true);

        await reclaimer.Schedule();

        Assert.That(bgCalled, Is.False);
    }

    [Test]
    public async Task TrayMemoryReclaimer_CancelPreventsBothPhases()
    {
        var called = 0;
        using TrayMemoryReclaimer reclaimer = new(
            TimeSpan.FromMilliseconds(100),
            _ =>
            {
                Interlocked.Increment(ref called);
                return Task.FromResult(true);
            },
            () => Interlocked.Increment(ref called));

        Task pending = reclaimer.Schedule();
        reclaimer.Cancel();
        await pending;
        await Task.Delay(130);

        Assert.That(called, Is.Zero);
    }
}
