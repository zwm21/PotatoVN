using System.Globalization;
using GalgameManager.Helpers.Phrase;

namespace GalgameManager.Test.Helpers.Phraser;

[TestFixture]
public class BgmPhraserBirthDateTest
{
    [TestCase(null, null, null, null)]
    [TestCase(0, 0, 0, null)]
    [TestCase(1, 1, 1, null)]
    [TestCase(2000, 2, 29, "2000-02-29")]
    [TestCase(1900, 2, 29, null)]
    [TestCase(2000, 2, 30, null)]
    [TestCase(2000, 13, 1, null)]
    [TestCase(2000, 1, 0, "2000-01-01")]
    [TestCase(0, 10, 5, "0001-10-05")]
    [TestCase(null, 10, 5, "0001-10-05")]
    [TestCase(-1, 1, 1, null)]
    [TestCase(10000, 1, 1, null)]
    [TestCase(2024, 0, 0, "2024-01-01")]
    [TestCase(2024, -1, 1, null)]
    [TestCase(2024, 1, -1, null)]
    [TestCase(9999, 12, 31, "9999-12-31")]
    public void TryCreateBirthDate_HandlesMissingAndInvalidValues(
        int? year, int? month, int? day, string? expected)
    {
        DateTime? actual = BgmPhraser.TryCreateBirthDate(year, month, day);
        DateTime? expectedDate = expected is null
            ? null
            : DateTime.ParseExact(expected, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        Assert.That(actual, Is.EqualTo(expectedDate));
    }
}
