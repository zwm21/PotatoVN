using Windows.Foundation;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class InstantTooltipManagerTest
{
    [Test]
    public void ComputeTooltipPosition_InsideViewport_OffsetsBelowRightOfCursor()
    {
        Point pos = InstantTooltipManager.ComputeTooltipPosition(
            pointer: new Point(200, 150),
            tooltipSize: new Size(120, 32),
            viewportSize: new Size(1280, 720));

        Assert.Multiple(() =>
        {
            Assert.That(pos.X, Is.EqualTo(214));
            Assert.That(pos.Y, Is.EqualTo(168));
        });
    }

    [Test]
    public void ComputeTooltipPosition_NearRightEdge_FlipsToLeftOfCursor()
    {
        Point pos = InstantTooltipManager.ComputeTooltipPosition(
            pointer: new Point(1220, 150),
            tooltipSize: new Size(120, 32),
            viewportSize: new Size(1280, 720));

        Assert.Multiple(() =>
        {
            Assert.That(pos.X, Is.EqualTo(1220 - 120 - 12));
            Assert.That(pos.Y, Is.EqualTo(168));
        });
    }

    [Test]
    public void ComputeTooltipPosition_NearBottomEdge_FlipsAboveCursor()
    {
        Point pos = InstantTooltipManager.ComputeTooltipPosition(
            pointer: new Point(200, 690),
            tooltipSize: new Size(120, 36),
            viewportSize: new Size(1280, 720));

        Assert.Multiple(() =>
        {
            Assert.That(pos.X, Is.EqualTo(214));
            Assert.That(pos.Y, Is.EqualTo(690 - 36 - 12));
        });
    }

    [Test]
    public void ComputeTooltipPosition_NearBottomRightCorner_FlipsBothAxes()
    {
        Point pos = InstantTooltipManager.ComputeTooltipPosition(
            pointer: new Point(1240, 700),
            tooltipSize: new Size(150, 40),
            viewportSize: new Size(1280, 720));

        Assert.Multiple(() =>
        {
            Assert.That(pos.X, Is.EqualTo(1240 - 150 - 12));
            Assert.That(pos.Y, Is.EqualTo(700 - 40 - 12));
        });
    }

    [Test]
    public void ComputeTooltipPosition_TinyViewport_ClampsToMargin()
    {
        Point pos = InstantTooltipManager.ComputeTooltipPosition(
            pointer: new Point(50, 40),
            tooltipSize: new Size(200, 100),
            viewportSize: new Size(100, 80));

        Assert.Multiple(() =>
        {
            Assert.That(pos.X, Is.EqualTo(8));
            Assert.That(pos.Y, Is.EqualTo(8));
        });
    }

    [Test]
    public void NormalizeTooltipContent_NullAndWhitespace_ReturnsNull()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InstantTooltipManager.NormalizeTooltipContent(null), Is.Null);
            Assert.That(InstantTooltipManager.NormalizeTooltipContent(string.Empty), Is.Null);
            Assert.That(InstantTooltipManager.NormalizeTooltipContent("   \t\r\n "), Is.Null);
        });
    }

    [Test]
    public void NormalizeTooltipContent_NonEmptyStringAndObject_Preserved()
    {
        object custom = new();
        Assert.Multiple(() =>
        {
            Assert.That(InstantTooltipManager.NormalizeTooltipContent("编辑游玩状态"), Is.EqualTo("编辑游玩状态"));
            Assert.That(InstantTooltipManager.NormalizeTooltipContent(custom), Is.SameAs(custom));
        });
    }
}
