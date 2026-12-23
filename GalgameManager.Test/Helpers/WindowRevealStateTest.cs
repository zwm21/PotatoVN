using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class WindowRevealStateTest
{
    [Test]
    public void Begin_InvalidatesPreviousGeneration()
    {
        WindowRevealState state = new();
        long first = state.Begin();

        Assert.That(state.IsCurrent(first), Is.True);
        long second = state.Begin();
        Assert.Multiple(() =>
        {
            Assert.That(second, Is.GreaterThan(first));
            Assert.That(state.IsCurrent(first), Is.False);
            Assert.That(state.IsCurrent(second), Is.True);
        });
    }

    [Test]
    public void Cancel_InvalidatesPendingReveal()
    {
        WindowRevealState state = new();
        long generation = state.Begin();

        state.Cancel();

        Assert.That(state.IsCurrent(generation), Is.False);
    }

    [TestCase(true, false, false, false, false)]
    [TestCase(false, false, false, false, true)]
    [TestCase(true, true, false, false, true)]
    [TestCase(true, false, true, false, true)]
    [TestCase(true, false, false, true, true)]
    public void ShouldCloakOnRestore_OnlyCloaksWhenNeeded(
        bool isVisibleOnScreen,
        bool isMinimized,
        bool isContentHidden,
        bool hasPendingCloak,
        bool expected)
    {
        Assert.That(WindowRevealState.ShouldCloakOnRestore(
            isVisibleOnScreen, isMinimized, isContentHidden, hasPendingCloak), Is.EqualTo(expected));
    }
}
