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
    public void GalgameUris_ReadAndNormalizeExpectedIds()
    {
        Galgame game = new();
        game.Ids[(int)RssType.Bangumi] = " 123 ";
        game.Ids[(int)RssType.Vndb] = "v456";
        game.Ids[(int)RssType.Steam] = " 789 ";

        Assert.Multiple(() =>
        {
            Assert.That(ExternalWebsiteHelper.TryGetGalgameBangumiUri(game)?.AbsoluteUri,
                Is.EqualTo("https://bgm.tv/subject/123"));
            Assert.That(ExternalWebsiteHelper.TryGetGalgameVndbUri(game)?.AbsoluteUri,
                Is.EqualTo("https://vndb.org/v456"));
            Assert.That(ExternalWebsiteHelper.TryGetGalgameSteamUri(game)?.AbsoluteUri,
                Is.EqualTo("https://store.steampowered.com/app/789"));
        });
    }

    [TestCase("123", "https://bgm.tv/character/123")]
    [TestCase(" 456 ", "https://bgm.tv/character/456")]
    public void TryGetCharacterBangumiUri_ValidIdReturnsExpectedUri(string rawId, string expectedUrl)
    {
        GalgameCharacter character = new();
        character.Ids[(int)RssType.Bangumi] = rawId;

        Uri? uri = ExternalWebsiteHelper.TryGetCharacterBangumiUri(character);

        Assert.That(uri?.AbsoluteUri, Is.EqualTo(expectedUrl));
        Assert.That(uri?.Scheme, Is.EqualTo(Uri.UriSchemeHttps));
    }

    [TestCase("v123", "https://vndb.org/v123")]
    [TestCase("123", "https://vndb.org/v123")]
    [TestCase(" V456 ", "https://vndb.org/v456")]
    public void TryGetGalgameVndbUri_NormalizesVnPrefix(string rawId, string expectedUrl)
    {
        Galgame game = new();
        game.Ids[(int)RssType.Vndb] = rawId;

        Assert.That(ExternalWebsiteHelper.TryGetGalgameVndbUri(game)?.AbsoluteUri,
            Is.EqualTo(expectedUrl));
    }

    [TestCase("c123", "https://vndb.org/c123")]
    [TestCase("C456", "https://vndb.org/c456")]
    [TestCase(" 789 ", "https://vndb.org/c789")]
    public void TryGetCharacterVndbUri_NormalizesCharacterPrefix(string rawId, string expectedUrl)
    {
        GalgameCharacter character = new();
        character.Ids[(int)RssType.Vndb] = rawId;

        Assert.That(ExternalWebsiteHelper.TryGetCharacterVndbUri(character)?.AbsoluteUri,
            Is.EqualTo(expectedUrl));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("+1")]
    [TestCase("12a")]
    [TestCase("1,234")]
    [TestCase("https://bgm.tv/subject/1")]
    [TestCase("2147483648")]
    public void GalgameAndCharacterBangumiUris_InvalidIdReturnsNull(string? rawId)
    {
        Galgame game = new();
        game.Ids[(int)RssType.Bangumi] = rawId;
        GalgameCharacter character = new();
        character.Ids[(int)RssType.Bangumi] = rawId;

        Assert.Multiple(() =>
        {
            Assert.That(ExternalWebsiteHelper.TryGetGalgameBangumiUri(game), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetCharacterBangumiUri(character), Is.Null);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("+1")]
    [TestCase("12a")]
    [TestCase("app123")]
    [TestCase("https://store.steampowered.com/app/123")]
    public void TryGetGalgameSteamUri_InvalidIdReturnsNull(string? rawId)
    {
        Galgame game = new();
        game.Ids[(int)RssType.Steam] = rawId;

        Assert.That(ExternalWebsiteHelper.TryGetGalgameSteamUri(game), Is.Null);
    }

    [TestCase("vv123")]
    [TestCase("c123")]
    [TestCase("s123")]
    [TestCase("v0")]
    [TestCase("v-1")]
    [TestCase("v+1")]
    [TestCase("v12a")]
    public void TryGetGalgameVndbUri_InvalidPrefixOrIdReturnsNull(string rawId)
    {
        Galgame game = new();
        game.Ids[(int)RssType.Vndb] = rawId;

        Assert.That(ExternalWebsiteHelper.TryGetGalgameVndbUri(game), Is.Null);
    }

    [TestCase("cc123")]
    [TestCase("v123")]
    [TestCase("s123")]
    [TestCase("c0")]
    [TestCase("c-1")]
    [TestCase("c+1")]
    [TestCase("c12a")]
    public void TryGetCharacterVndbUri_InvalidPrefixOrIdReturnsNull(string rawId)
    {
        GalgameCharacter character = new();
        character.Ids[(int)RssType.Vndb] = rawId;

        Assert.That(ExternalWebsiteHelper.TryGetCharacterVndbUri(character), Is.Null);
    }

    [Test]
    public void GalgameAndCharacterUris_HandleNullModelsAndIdsSafely()
    {
        Galgame nullIdsGame = new() { Ids = null! };
        Galgame shortIdsGame = new() { Ids = [] };
        GalgameCharacter nullIdsCharacter = new() { Ids = null! };
        GalgameCharacter shortIdsCharacter = new() { Ids = [] };

        Assert.Multiple(() =>
        {
            Assert.That(ExternalWebsiteHelper.TryGetGalgameBangumiUri(null), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameVndbUri(null), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameSteamUri(null), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetCharacterBangumiUri(null), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetCharacterVndbUri(null), Is.Null);

            Assert.That(ExternalWebsiteHelper.TryGetGalgameBangumiUri(nullIdsGame), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameVndbUri(nullIdsGame), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameSteamUri(nullIdsGame), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameBangumiUri(shortIdsGame), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameVndbUri(shortIdsGame), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetGalgameSteamUri(shortIdsGame), Is.Null);

            Assert.That(ExternalWebsiteHelper.TryGetCharacterBangumiUri(nullIdsCharacter), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetCharacterVndbUri(nullIdsCharacter), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetCharacterBangumiUri(shortIdsCharacter), Is.Null);
            Assert.That(ExternalWebsiteHelper.TryGetCharacterVndbUri(shortIdsCharacter), Is.Null);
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
