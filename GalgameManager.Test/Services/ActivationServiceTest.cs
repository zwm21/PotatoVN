using GalgameManager.Services;

namespace GalgameManager.Test.Services;

[TestFixture]
public class ActivationServiceTest
{
    [TestCase(false, false, false, true)]
    [TestCase(false, false, true, true)]
    [TestCase(true, false, false, false)]
    [TestCase(true, false, true, false)]
    [TestCase(false, true, false, true)]
    [TestCase(false, true, true, false)]
    public void ShouldActivateWindow_MatchesRestartAndStartupTaskRules(bool isRestart, bool isStartupTask,
        bool minToTrayWhenAutoStart, bool expected)
    {
        Assert.That(ActivationService.ShouldActivateWindow(isRestart, isStartupTask, minToTrayWhenAutoStart),
            Is.EqualTo(expected));
    }

    [Test]
    public async Task ShowWindowBeforeSourceStartAsync_ActivateTrue_ShowsWindowBeforeStartingSources()
    {
        List<string> order = [];

        await ActivationService.ShowWindowBeforeSourceStartAsync(true,
            () => order.Add("show"),
            () =>
            {
                order.Add("start");
                return Task.CompletedTask;
            });

        Assert.That(order, Is.EqualTo(new[] { "show", "start" }));
    }

    [Test]
    public async Task ShowWindowBeforeSourceStartAsync_ActivateFalse_DoesNotShowWindow()
    {
        List<string> order = [];

        await ActivationService.ShowWindowBeforeSourceStartAsync(false,
            () => order.Add("show"),
            () =>
            {
                order.Add("start");
                return Task.CompletedTask;
            });

        Assert.That(order, Is.EqualTo(new[] { "start" }));
    }

    [Test]
    public void ShowWindowBeforeSourceStartAsync_SourceStartFailure_PropagatesAfterWindowShown()
    {
        List<string> order = [];

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ActivationService.ShowWindowBeforeSourceStartAsync(true,
                () => order.Add("show"),
                () =>
                {
                    order.Add("start");
                    return Task.FromException(new InvalidOperationException("source start failed"));
                }));

        Assert.That(order, Is.EqualTo(new[] { "show", "start" }));
    }
}
