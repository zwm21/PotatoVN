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

    [TestCase("原画", Career.Painter)]
    [TestCase("人物设定", Career.Painter)]
    [TestCase("剧本", Career.Writer)]
    [TestCase("脚本", Career.Writer)]
    [TestCase("系列构成", Career.Writer)]
    [TestCase("音乐", Career.Musician)]
    [TestCase("主题歌演出", Career.Musician)]
    [TestCase("主题歌作词", Career.Musician)]
    [TestCase("导演", Career.Producer)]
    [TestCase("企画", Career.Producer)]
    [TestCase("程序", Career.Programmer)]
    [TestCase("协力", Career.Unknown)]
    public void MapStaffRelation_CoversCommonBangumiRoles(string relation, Career expected)
    {
        Assert.That(BgmPhraser.MapStaffRelation(relation), Does.Contain(expected));
    }

    [Test]
    public void ParseStaffAliases_SplitsEqualsAndSkipsPrimaryNames()
    {
        List<InfoBoxItemDto> infobox =
        [
            new()
            {
                key = "别名",
                value = new JArray
                {
                    new JObject { ["v"] = "高橋 千晶" },
                    new JObject { ["v"] = "朱野灯華＝AYAKO＝高橋 千晶" },
                    new JObject { ["k"] = "日文名", ["v"] = "たかはし 智秋" },
                    new JObject { ["k"] = "纯假名", ["v"] = "たかはし ちあき" },
                    new JObject { ["k"] = "昵称", ["v"] = "チアキんぐ" },
                },
            },
        ];

        List<string> aliases = BgmPhraser.ParseStaffAliases(infobox, "高桥智秋", "たかはし智秋", "Takahashi Chiaki");

        Assert.That(aliases, Is.EqualTo(new[] { "高橋 千晶", "朱野灯華", "AYAKO", "チアキんぐ" }));
    }

    [Test]
    public void ParseStaffAliases_SplitsNicknameOnJapaneseComma()
    {
        List<InfoBoxItemDto> infobox =
        [
            new()
            {
                key = "别名",
                value = new JArray
                {
                    new JObject { ["k"] = "昵称", ["v"] = "おのりょー、なずなん、五行Mずな" },
                    new JObject { ["v"] = "A、B" },
                },
            },
        ];

        List<string> aliases = BgmPhraser.ParseStaffAliases(infobox, "小野 涼子");

        Assert.That(aliases, Is.EqualTo(new[] { "おのりょー", "なずなん", "五行Mずな", "A、B" }));
    }

    [Test]
    public void ExtractCharacterActors_FiltersPlaceholderNoVoicePerson()
    {
        RelatedCharacterDto dto = new()
        {
            id = 16501,
            name = "冬谷和臣",
            type = CharacterTypeDto.Character,
            relation = "主角",
            actors =
            [
                new PersonDto
                {
                    id = 16194, name = "没有人", type = PersonTypeDto.person,
                    career = [PersonCareerDto.seiyu], short_summary = string.Empty,
                },
                new PersonDto
                {
                    id = 4604, name = "たかはし智秋", type = PersonTypeDto.person,
                    career = [PersonCareerDto.seiyu], short_summary = string.Empty,
                },
            ],
        };

        List<CharacterActorRef> actors = BgmPhraser.ExtractCharacterActors(dto);

        Assert.That(actors.Select(a => a.BangumiId), Is.EqualTo(new[] { "4604" }));
    }

    [Test]
    public void FilterRelatedGameSubjects_AndCharacterSubjects_KeepGamesOnly()
    {
        List<RelatedSubjectDto> related =
        [
            new() { id = 1, type = 2, name = "Anime", relation = "动画" },
            new() { id = 2, type = 4, name = "FD", name_cn = "资料片", relation = "资料片、外传" },
        ];
        List<CharacterSubjectDto> appearances =
        [
            new() { id = 10, type = 3, name = "OST", staff = "主角" },
            new() { id = 20, type = 4, name = "春色桜瀬", name_cn = "", staff = "主角" },
        ];

        Assert.Multiple(() =>
        {
            List<RelatedGameRef> games = BgmPhraser.FilterRelatedGameSubjects(related);
            Assert.That(games, Has.Count.EqualTo(1));
            Assert.That(games[0].BangumiId, Is.EqualTo("2"));
            Assert.That(games[0].NameCn, Is.EqualTo("资料片"));

            List<CharacterAppearanceRef> charGames = BgmPhraser.FilterCharacterGameSubjects(appearances);
            Assert.That(charGames, Has.Count.EqualTo(1));
            Assert.That(charGames[0].BangumiId, Is.EqualTo("20"));
            Assert.That(charGames[0].Staff, Is.EqualTo("主角"));
        });
    }
}
