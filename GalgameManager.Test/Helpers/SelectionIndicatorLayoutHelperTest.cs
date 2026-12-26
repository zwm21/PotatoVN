using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class SelectionIndicatorLayoutHelperTest
{
    [Test]
    public void Expanded_NormalBounds_AreAccepted()
    {
        Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(0, 70, 72, 70), Is.True);
    }

    [Test]
    public void Expanded_MarginEdgeBounds_AreAccepted()
    {
        Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(-1, 69, 72, 70), Is.True);
    }

    [TestCase(-1, 47, 48, 48)]
    [TestCase(-12, 58, 48, 70)]
    public void Compact_NarrowPaneBounds_AreAccepted(double left, double right, double paneWidth, double itemWidth)
    {
        Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(left, right, paneWidth, itemWidth), Is.True);
    }

    [Test]
    public void SplitViewDefaultWidth_TransientCenteredBounds_AreRejected()
    {
        // SplitView 默认 320 宽、项宽 70：-1 + (320 - 70) / 2 = 124
        Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(124, 194, 72, 70), Is.False);
    }

    [Test]
    public void OutOfRangeAndInvalidNumbers_AreRejected()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(0, 77, 72, 70), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(double.NaN, 70, 72, 70), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(0, double.PositiveInfinity, 72, 70), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(0, 70, 0, 70), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.IsBoundsWithinPane(0, 70, 72, 0), Is.False);
        });
    }
}
