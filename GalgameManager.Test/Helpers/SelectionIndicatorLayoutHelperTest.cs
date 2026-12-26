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

    [Test]
    public void HorizontalPill_NormalItem_CentersFixedWidthPill()
    {
        bool ok = SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
            0, 80, 40, 400, 48, 16, 3, 0,
            out double x, out double y);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(32));
            Assert.That(y, Is.EqualTo(37));
        });
    }

    [Test]
    public void HorizontalPill_DifferentItemWidths_KeepFixedWidthAndOnlyShiftX()
    {
        bool narrow = SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
            10, 70, 40, 400, 48, 16, 3, 0, out double narrowX, out _);
        bool wide = SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
            10, 170, 40, 400, 48, 16, 3, 0, out double wideX, out _);

        Assert.Multiple(() =>
        {
            Assert.That(narrow, Is.True);
            Assert.That(wide, Is.True);
            // 居中公式：(left + right - 16) / 2；宽度固定 16，仅 x 变化
            Assert.That(narrowX, Is.EqualTo(32));
            Assert.That(wideX, Is.EqualTo(82));
        });
    }

    [Test]
    public void HorizontalPill_WithBottomInset_LiftsPill()
    {
        bool ok = SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
            4, 84, 44, 400, 48, 16, 3, 4,
            out double x, out double y);

        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(x, Is.EqualTo(36));
            Assert.That(y, Is.EqualTo(37));
        });
    }

    [Test]
    public void HorizontalPill_OutOfBoundsOrOverflow_IsRejected()
    {
        Assert.Multiple(() =>
        {
            // 项越出宿主右侧（如「更多」溢出菜单 / 启动瞬态坐标）
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                124, 194, 40, 120, 48, 16, 3, 0, out _, out _), Is.False);
            // 项左侧越过 -2 容差
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                -3, 70, 40, 400, 48, 16, 3, 0, out _, out _), Is.False);
            // 纵向落在宿主顶部菜单栏之外
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, 80, 60, 400, 48, 16, 3, 4, out _, out _), Is.False);
            // 项过窄导致居中短条左侧越界
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, 10, 40, 400, 48, 16, 3, 0, out _, out _), Is.False);
        });
    }

    [Test]
    public void HorizontalPill_InvalidNumbers_AreRejected()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                double.NaN, 80, 40, 400, 48, 16, 3, 0, out _, out _), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, double.PositiveInfinity, 40, 400, 48, 16, 3, 0, out _, out _), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, 80, 40, 0, 48, 16, 3, 0, out _, out _), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, 80, 40, 400, 48, 0, 3, 0, out _, out _), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, 80, 40, 400, 48, 16, 0, 0, out _, out _), Is.False);
            Assert.That(SelectionIndicatorLayoutHelper.TryComputeHorizontalPillGeometry(
                0, 80, 40, 400, 48, 16, 3, -1, out _, out _), Is.False);
        });
    }
}
