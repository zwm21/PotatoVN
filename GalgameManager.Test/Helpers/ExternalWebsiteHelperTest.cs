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

    [Test]
    public void CategoryUris_PreferStoredVndbAndReadBangumiId()
    {
        Category category = new("SMEE")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "7418"),
        };
        Producer producer = new("p328", "SMEE", "SMEE", []);

        Assert.Multiple(() =>
        {
            Assert.That(ExternalWebsiteHelper.TryGetCategoryBangumiUri(category)?.AbsoluteUri,
                Is.EqualTo("https://bgm.tv/person/7418"));
            Assert.That(ExternalWebsiteHelper.TryGetCategoryVndbUri(category, producer)?.AbsoluteUri,
                Is.EqualTo("https://vndb.org/p328"));
            category.Ids = ExternalWebsiteHelper.SetId(category.Ids, RssType.Vndb, "p999");
            Assert.That(ExternalWebsiteHelper.TryGetCategoryVndbUri(category, producer)?.AbsoluteUri,
                Is.EqualTo("https://vndb.org/p999"));
        });
    }

    [Test]
    public void MergeIds_PreservesOtherSourcesAndHonorsOverwriteFlag()
    {
        string?[] existing = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "s123");
        existing = ExternalWebsiteHelper.SetId(existing, RssType.Bangumi, "100");
        string?[] incoming = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "200");
        incoming = ExternalWebsiteHelper.SetId(incoming, RssType.Ymgal, "300");

        string?[] keepExisting = ExternalWebsiteHelper.MergeIds(existing, incoming, overwriteExisting: false);
        string?[] overwrite = ExternalWebsiteHelper.MergeIds(existing, incoming, overwriteExisting: true);

        Assert.Multiple(() =>
        {
            Assert.That(keepExisting[(int)RssType.Vndb], Is.EqualTo("s123"));
            Assert.That(keepExisting[(int)RssType.Bangumi], Is.EqualTo("100"));
            Assert.That(keepExisting[(int)RssType.Ymgal], Is.EqualTo("300"));

            Assert.That(overwrite[(int)RssType.Vndb], Is.EqualTo("s123"));
            Assert.That(overwrite[(int)RssType.Bangumi], Is.EqualTo("200"));
            Assert.That(overwrite[(int)RssType.Ymgal], Is.EqualTo("300"));

            Assert.That(ExternalWebsiteHelper.AreIdsEqual(null, new string?[2]), Is.True);
            Assert.That(ExternalWebsiteHelper.AreIdsEqual(existing, keepExisting), Is.False);
        });
    }
}
