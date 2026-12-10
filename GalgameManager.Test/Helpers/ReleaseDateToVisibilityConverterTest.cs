using GalgameManager.Helpers.Converter;
using Microsoft.UI.Xaml;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ReleaseDateToVisibilityConverterTest
{
    [Test]
    public void Convert_HandlesValidSentinelAndInvertedVisibility()
    {
        ReleaseDateToVisibilityConverter converter = new();

        Assert.Multiple(() =>
        {
            Assert.That(converter.Convert(new DateTime(2024, 5, 20), typeof(Visibility), null, string.Empty),
                Is.EqualTo(Visibility.Visible));
            Assert.That(converter.Convert(new DateTime(2024, 5, 20), typeof(Visibility), "false", string.Empty),
                Is.EqualTo(Visibility.Collapsed));

            Assert.That(converter.Convert(DateTime.MinValue, typeof(Visibility), null, string.Empty),
                Is.EqualTo(Visibility.Collapsed));
            Assert.That(converter.Convert(new DateTime(1, 5, 20), typeof(Visibility), null, string.Empty),
                Is.EqualTo(Visibility.Collapsed));
            Assert.That(converter.Convert(new DateTime(1900, 1, 1), typeof(Visibility), null, string.Empty),
                Is.EqualTo(Visibility.Collapsed));
            Assert.That(converter.Convert(null, typeof(Visibility), null, string.Empty),
                Is.EqualTo(Visibility.Collapsed));

            Assert.That(converter.Convert(DateTime.MinValue, typeof(Visibility), "false", string.Empty),
                Is.EqualTo(Visibility.Visible));
            Assert.That(converter.Convert(DateTime.MinValue, typeof(Visibility), "False", string.Empty),
                Is.EqualTo(Visibility.Visible));
            Assert.That(converter.Convert(null, typeof(Visibility), false, string.Empty),
                Is.EqualTo(Visibility.Visible));
        });
    }
}
