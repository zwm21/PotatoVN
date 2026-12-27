using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ImageDecodeHelperTest
{
    [TestCase(800u, 450u, 2560, 1440)]
    [TestCase(1920u, 1080u, 2560, 1440)]
    [TestCase(2560u, 1440u, 2560, 1440)]
    [TestCase(0u, 1080u, 2560, 1440)]
    [TestCase(1920u, 0u, 2560, 1440)]
    [TestCase(3840u, 2160u, 0, 1440)]
    [TestCase(3840u, 2160u, 2560, -1)]
    public void ComputeBoundedDecodeWidth_WhenWithinBoundsOrInvalid_ReturnsNull(
        uint width, uint height, int maxWidth, int maxHeight)
    {
        Assert.That(ImageDecodeHelper.ComputeBoundedDecodeWidth(width, height, maxWidth, maxHeight), Is.Null);
    }

    [TestCase(3840u, 2160u, 2560, 1440, 2560)]
    [TestCase(5120u, 1440u, 2560, 1440, 2560)]
    [TestCase(2000u, 4000u, 2560, 1440, 720)]
    [TestCase(1200u, 2880u, 2560, 1440, 600)]
    public void ComputeBoundedDecodeWidth_WhenExceedingBounds_ScalesProportionally(
        uint width, uint height, int maxWidth, int maxHeight, int expectedWidth)
    {
        Assert.That(
            ImageDecodeHelper.ComputeBoundedDecodeWidth(width, height, maxWidth, maxHeight),
            Is.EqualTo(expectedWidth));
    }
}
