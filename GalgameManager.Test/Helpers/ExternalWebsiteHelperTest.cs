using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ExternalWebsiteHelperTest
{
    [TestCase("12345", "https://bgm.tv/person/12345")]
    [TestCase(" 678 ", "https://bgm.tv/person/678")]
    public void TryCreateBangumiPersonUri_ValidIdReturnsExpectedUri(string rawId, string expectedUrl)
    {
        Uri? uri = ExternalWebsiteHelper.TryCreateBangumiPersonUri(rawId);

        Assert.That(uri?.AbsoluteUri, Is.EqualTo(expectedUrl));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("+12")]
    [TestCase("12a")]
    [TestCase("p12")]
    [TestCase("1,234")]
    public void TryCreateBangumiPersonUri_InvalidIdReturnsNull(string? rawId)
    {
        Assert.That(ExternalWebsiteHelper.TryCreateBangumiPersonUri(rawId), Is.Null);
    }

    [TestCase("s123", 's', "https://vndb.org/s123")]
    [TestCase("S456", 's', "https://vndb.org/s456")]
    [TestCase("789", 's', "https://vndb.org/s789")]
    [TestCase(" s42 ", 's', "https://vndb.org/s42")]
    [TestCase("p1", 'p', "https://vndb.org/p1")]
    [TestCase("P6", 'p', "https://vndb.org/p6")]
    [TestCase("10", 'p', "https://vndb.org/p10")]
    public void TryCreateVndbEntityUri_NormalizesPrefix(string rawId, char prefix, string expectedUrl)
    {
        Uri? uri = ExternalWebsiteHelper.TryCreateVndbEntityUri(rawId, prefix);

        Assert.That(uri?.AbsoluteUri, Is.EqualTo(expectedUrl));
    }

    [TestCase(null, 's')]
    [TestCase("", 's')]
    [TestCase("s", 's')]
    [TestCase("s0", 's')]
    [TestCase("s-1", 's')]
    [TestCase("s+1", 's')]
    [TestCase("ss12", 's')]
    [TestCase("v12", 's')]
    [TestCase("p12", 's')]
    [TestCase("s12", 'p')]
    [TestCase("p0", 'p')]
    [TestCase("-1", 'p')]
    public void TryCreateVndbEntityUri_InvalidIdReturnsNull(string? rawId, char prefix)
    {
        Assert.That(ExternalWebsiteHelper.TryCreateVndbEntityUri(rawId, prefix), Is.Null);
    }

    [Test]
    public void TryGetStaffUris_HandlesShortOrNullIdsSafely()
    {
        Staff shortIdsStaff = new() { Ids = [] };
        Staff nullIdsStaff = new() { Ids = null! };

        Assert.Multiple(() =>
        {
            Assert.That(ExternalWebsiteHelper.TryGetStaffBangumiUri(null), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetStaffVndbUri(null), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetStaffBangumiUri(shortIdsStaff), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetStaffVndbUri(shortIdsStaff), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetStaffBangumiUri(nullIdsStaff), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetStaffVndbUri(nullIdsStaff), Is.Null);
        });
    }

    [Test]
    public void TryGetStaffAndProducerUris_ReadsExpectedFields()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        staff.Ids[(int)RssType.Vndb] = "s45";
        Producer producer = new("p6", "TYPE-MOON", "TYPE-MOON", []);

        Assert.Multiple(() =>
        {
            Assert.That(ExternalWebsiteHelper.TryGetStaffBangumiUri(staff)?.AbsoluteUri,
                Is.EqualTo("https://bgm.tv/person/1173"));
            Assert.That(ExternalWebsiteHelper.TryGetStaffVndbUri(staff)?.AbsoluteUri,
                Is.EqualTo("https://vndb.org/s45"));
            Assert.That(ExternalWebsiteHelper.TryGetProducerVndbUri(producer)?.AbsoluteUri,
                Is.EqualTo("https://vndb.org/p6"));
            Assert.That(ExternalWebsiteHelper.TryGetProducerVndbUri(null), Is.Null);
        });
    }
}
