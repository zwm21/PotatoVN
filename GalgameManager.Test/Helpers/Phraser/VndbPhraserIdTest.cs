using GalgameManager.Enums;
using GalgameManager.Helpers.API;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using Moq;

namespace GalgameManager.Test.Helpers.Phraser;

[TestFixture]
public class VndbPhraserIdTest
{
    [TestCase("17", "v17")]
    [TestCase("v17", "v17")]
    [TestCase("42", "v42")]
    [TestCase("v42", "v42")]
    public async Task GetVndbId_ShouldNormalize_ToVnId(string storedId, string expectedVnId)
    {
        VndbPhraser phraser = new();
        Galgame input = new("dummy");
        input.Ids[(int)RssType.Vndb] = storedId;

        string? vnId = await phraser.GetVndbIdAsync(input);

        Assert.That(vnId, Is.EqualTo(expectedVnId));
    }

    [Test]
    public async Task GetGalgameInfo_StripsCharacterPrefixFromVndbId()
    {
        Mock<IVndbApi> api = new();
        api.Setup(x => x.GetVisualNovelAsync(It.IsAny<VndbQuery>()))
            .ReturnsAsync(new VndbResponse<VndbVn>
            {
                Results = [new() { Id = "v1", Title = "game" }],
            });
        api.Setup(x => x.GetReleaseAsync(It.IsAny<VndbQuery>()))
            .ReturnsAsync(new VndbResponse<VndbRelease> { Results = [] });
        api.Setup(x => x.GetVnCharacterAsync(It.IsAny<VndbQuery>()))
            .ReturnsAsync(new VndbResponse<VndbCharacter>
            {
                Results = [new() { Id = "c123", Name = "character" }],
            });
        VndbPhraser phraser = new(api.Object);
        Galgame input = new("dummy") { Ids = { [(int)RssType.Vndb] = "v1" } };

        Galgame? result = await phraser.GetGalgameInfo(input);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Characters, Has.Count.EqualTo(1));
        Assert.That(result.Characters[0].Ids[(int)RssType.Vndb], Is.EqualTo("123"));
    }

    [TestCase("v32811", 32811)]
    [TestCase("32811", 32811)]
    [TestCase("v_invalid", 0)]
    [TestCase("", 0)]
    public void GetId_ShouldParseValidOrReturnZero(string rawId, int expected)
    {
        Assert.That(VndbPhraser.GetId(rawId), Is.EqualTo(expected));
    }

    [TestCase("123", "v123")]
    [TestCase("v123", "123")]
    [TestCase("V123", "v123")]
    [TestCase(" v123 ", "123")]
    public void FindMatchingGalgame_UsesNormalizedVndbId(string storedId, string listItemId)
    {
        Galgame expected = new("match") { Ids = { [(int)RssType.Vndb] = storedId } };
        Galgame other = new("other") { Ids = { [(int)RssType.Vndb] = "v999" } };

        Galgame? actual = VndbPhraser.FindMatchingGalgame([other, expected], listItemId);

        Assert.That(actual, Is.SameAs(expected));
    }

    [Test]
    public void FindMatchingGalgame_DoesNotUseBangumiId()
    {
        Galgame trap = new("trap")
        {
            Ids =
            {
                [(int)RssType.Bangumi] = "123",
                [(int)RssType.Vndb] = "v999",
            },
        };

        Assert.That(VndbPhraser.FindMatchingGalgame([trap], "v123"), Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    [TestCase("v")]
    [TestCase("v0")]
    [TestCase("v_invalid")]
    [TestCase("r123")]
    public void FindMatchingGalgame_InvalidListIdDoesNotMatch(string? listItemId)
    {
        Galgame game = new("game") { Ids = { [(int)RssType.Vndb] = "123" } };

        Assert.That(VndbPhraser.FindMatchingGalgame([game], listItemId), Is.Null);
    }

    [Test]
    public void GetPlayTypeFromLabels_NoValidLabelReturnsNull()
    {
        Assert.Multiple(() =>
        {
            Assert.That(VndbPhraser.GetPlayTypeFromLabels(null), Is.Null);
            Assert.That(VndbPhraser.GetPlayTypeFromLabels([]), Is.Null);
            Assert.That(VndbPhraser.GetPlayTypeFromLabels(
            [
                new UserLabel { Id = 0 },
                new UserLabel { Id = 7 },
                new UserLabel { Id = 8 },
            ]), Is.Null);
        });
    }

    [Test]
    public void GetPlayTypeFromLabels_UsesFirstValidLabel()
    {
        PlayType? actual = VndbPhraser.GetPlayTypeFromLabels(
        [
            new UserLabel { Id = 7 },
            new UserLabel { Id = 2 },
            new UserLabel { Id = 1 },
        ]);

        Assert.That(actual, Is.EqualTo(PlayType.Played));
    }
}
