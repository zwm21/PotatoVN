using GalgameManager.Enums;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class BgmPhraserMappingTest
{
    [TestCase(PersonCareerDto.artist, Career.Musician)]
    [TestCase(PersonCareerDto.illustrator, Career.Painter)]
    [TestCase(PersonCareerDto.mangaka, Career.Painter)]
    [TestCase(PersonCareerDto.writer, Career.Writer)]
    [TestCase(PersonCareerDto.producer, Career.Producer)]
    [TestCase(PersonCareerDto.seiyu, Career.Seiyu)]
    [TestCase(PersonCareerDto.actor, Career.Unknown)]
    public void ToCareer_MapsBangumiCareersAccurately(PersonCareerDto input, Career expected)
    {
        Assert.That(input.ToCareer(), Is.EqualTo(expected));
    }

    [TestCase(1, "A")]
    [TestCase(2, "B")]
    [TestCase(3, "AB")]
    [TestCase(4, "O")]
    [TestCase(99, null)]
    public void ParseCharacterJson_MapsNumericBloodType(int bloodType, string? expected)
    {
        JObject json = new()
        {
            ["name"] = "Test",
            ["blood_type"] = bloodType,
        };

        GalgameCharacter character = BgmPhraser.ParseCharacterJson(json);

        Assert.Multiple(() =>
        {
            Assert.That(character.BloodType, Is.EqualTo(expected));
            Assert.That(character.Summary, Is.Empty);
        });
    }

    [Test]
    public void ParseCharacterJson_InfoBoxBloodTypeOverridesNumericAndSkipsNonStringValues()
    {
        JObject json = new()
        {
            ["name"] = "愛沢撫子",
            ["blood_type"] = 4,
            ["gender"] = null,
            ["infobox"] = new JArray
            {
                new JObject { ["key"] = "别名", ["value"] = new JArray { new JObject { ["k"] = "纯假名", ["v"] = "あいざわ なでしこ" } } },
                new JObject { ["key"] = "血型", ["value"] = "O型" },
                new JObject { ["key"] = "身高", ["value"] = new JArray { "160cm" } },
                new JObject { ["key"] = "生日", ["value"] = "5月29日" },
            },
        };

        GalgameCharacter character = BgmPhraser.ParseCharacterJson(json);

        Assert.Multiple(() =>
        {
            Assert.That(character.BloodType, Is.EqualTo("O型"));
            Assert.That(character.Height, Is.Null);
            Assert.That(character.BirthDate, Is.EqualTo("5月29日"));
            Assert.That(character.Gender, Is.EqualTo(Gender.Unknown));
            Assert.That(character.Summary, Is.Empty);
        });
    }
}
