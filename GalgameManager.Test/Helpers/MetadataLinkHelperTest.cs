using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Models;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class MetadataLinkHelperTest
{
    [Test]
    public void SortCharacters_PlacesProtagonistsBeforeSupportingAndPreservesOrder()
    {
        GalgameCharacter extra = new() { Name = "Extra", Relation = "客串" };
        GalgameCharacter sub1 = new() { Name = "Sub1", Relation = "配角" };
        GalgameCharacter main1 = new() { Name = "Main1", Relation = "主角" };
        GalgameCharacter main2 = new() { Name = "Main2", Relation = "主要人物" };
        GalgameCharacter unknown = new() { Name = "Unknown", Relation = "" };

        List<GalgameCharacter> sorted = MetadataLinkHelper.SortCharacters([extra, sub1, main1, unknown, main2]);

        Assert.That(sorted.Select(c => c.Name), Is.EqualTo(new[] { "Main1", "Main2", "Sub1", "Extra", "Unknown" }));
    }

    [Test]
    public void BuildStaffDisplayAliases_ProducesSubtitleAndDeduplicatesAliases()
    {
        Staff staff = new()
        {
            JapaneseName = "たかはし智秋",
            ChineseName = "高桥智秋",
            EnglishName = "Takahashi Chiaki",
            Aliases = ["高橋 千晶", "高桥智秋", "チアキんぐ", "高橋 千晶"],
        };

        (string? subtitle, List<string> aliases) = MetadataLinkHelper.BuildStaffDisplayAliases(staff);

        Assert.Multiple(() =>
        {
            Assert.That(subtitle, Is.EqualTo("高桥智秋 / Takahashi Chiaki"));
            Assert.That(aliases, Is.EqualTo(new[] { "高橋 千晶", "チアキんぐ" }));
        });
    }

    [Test]
    public void BuildStaffDisplayAliases_IgnoresWhitespaceWhenDeduplicatingNames()
    {
        Staff staff = new()
        {
            JapaneseName = "小野 涼子",
            ChineseName = "小野涼子",
            EnglishName = "Ono Ryouko",
            Aliases = ["小野　涼子", "五行なずな"],
        };

        (string? subtitle, List<string> aliases) = MetadataLinkHelper.BuildStaffDisplayAliases(staff);

        Assert.Multiple(() =>
        {
            Assert.That(subtitle, Is.EqualTo("Ono Ryouko"));
            Assert.That(aliases, Is.EqualTo(new[] { "五行なずな" }));
        });
    }

    [Test]
    public void BuildExternalGameWorks_FiltersNonGamesAndExcludesLinkedGames()
    {
        Galgame linked = new("春色桜瀬");
        linked.Ids[(int)RssType.Bangumi] = "105948";
        Galgame ownedUnlinked = new("アイドルマスター");
        ownedUnlinked.Ids[(int)RssType.Bangumi] = "235";

        List<PersonCharacterDto> chars =
        [
            new() { id = 1, subject_id = 105948, subject_type = 4, name = "愛沢撫子", staff = "主角", subject_name = "春色桜瀬" },
            new()
            {
                id = 2, subject_id = 235, subject_type = 4, name = "三浦あずさ", staff = "主角",
                subject_name = "アイドルマスター",
                images = new ImgDto { grid = "https://lain.bgm.tv/pic/crt/g/character-avatar.jpg" },
            },
            new() { id = 3, subject_id = 999, subject_type = 2, name = "AnimeChar", staff = "配角", subject_name = "Anime" },
            new() { id = 4, subject_id = 484, subject_type = 4, name = "三浦あずさ", staff = "配角", subject_name = "L4U", subject_name_cn = "偶像大师 L4U" },
        ];
        List<PersonSubjectDto> subjects =
        [
            new() { id = 484, type = 4, name = "L4U", name_cn = "偶像大师 L4U", staff = "主题歌演出", image = "https://lain.bgm.tv/pic/cover/l/484.jpg" },
            new() { id = 6184, type = 3, name = "Album", staff = "艺术家" },
        ];

        List<StaffExternalGameWork> works = MetadataLinkHelper.BuildExternalGameWorks(
            chars, subjects, [linked, ownedUnlinked], new HashSet<Guid> { linked.Uuid }, count => $" +{count}");

        Assert.Multiple(() =>
        {
            Assert.That(works.Select(w => w.BangumiId), Is.EqualTo(new[] { "235", "484" }));
            Assert.That(works[0].IsInLibrary, Is.True);
            Assert.That(works[0].LocalGame, Is.SameAs(ownedUnlinked));
            Assert.That(works[0].CardOpacity, Is.EqualTo(1.0));
            Assert.That(works[0].ImageUrl, Is.Null);
            Assert.That(works[1].IsInLibrary, Is.False);
            Assert.That(works[1].DisplayName, Is.EqualTo("偶像大师 L4U"));
            Assert.That(works[1].ImageUrl, Is.EqualTo("https://lain.bgm.tv/pic/cover/l/484.jpg"));
            Assert.That(works[1].CoverSource, Is.Null);
            Assert.That(works[1].DetailText, Is.EqualTo("三浦あずさ · 配角、主题歌演出"));
            Assert.That(works[1].TooltipText, Is.EqualTo("偶像大师 L4U\n三浦あずさ · 配角、主题歌演出"));
            Assert.That(works[1].CardOpacity, Is.LessThan(1.0));
        });

        works[1].ResolvedImageUrl = @"C:\cache\bgm_484.jpg";
        Assert.That(works[1].CoverSource, Is.EqualTo(@"C:\cache\bgm_484.jpg"));
    }

    [Test]
    public void BuildExternalGameWorks_UsesFormatMoreDetailsCallback()
    {
        List<PersonCharacterDto> chars =
        [
            new() { id = 1, subject_id = 500, subject_type = 4, name = "A", staff = "主角", subject_name = "Game" },
            new() { id = 2, subject_id = 500, subject_type = 4, name = "B", staff = "配角", subject_name = "Game" },
            new() { id = 3, subject_id = 500, subject_type = 4, name = "C", staff = "配角", subject_name = "Game" },
        ];

        List<StaffExternalGameWork> works = MetadataLinkHelper.BuildExternalGameWorks(
            chars, [], [], new HashSet<Guid>(), count => $" ({count} total)");

        Assert.That(works[0].DetailText, Is.EqualTo("A · 主角、B · 配角 (3 total)"));
    }

    [Test]
    public void GetVoicedCharactersInGame_IgnoresPlaceholderNoVoiceActor()
    {
        Staff placeholderStaff = new() { JapaneseName = "誰もいない" };
        placeholderStaff.Ids[(int)RssType.Bangumi] = MetadataLinkHelper.BangumiNoVoicePersonId.ToString();
        Galgame game = new("Game");
        game.Characters.Add(new GalgameCharacter
        {
            Name = "Hero",
            Actors = [new CharacterActorRef { Name = "没有人", BangumiId = "16194" }],
        });

        Assert.Multiple(() =>
        {
            Assert.That(MetadataLinkHelper.IsPlaceholderActor(game.Characters[0].Actors[0]), Is.True);
            Assert.That(MetadataLinkHelper.GetVoicedCharactersInGame(game, placeholderStaff), Is.Empty);
        });
    }

    [Test]
    public void GetVoicedCharactersInGame_MatchesByBangumiId()
    {
        Staff staff = new() { JapaneseName = "たかはし智秋" };
        staff.Ids[(int)RssType.Bangumi] = "4604";
        Galgame game = new("春色桜瀬");
        game.Characters.Add(new GalgameCharacter
        {
            Name = "愛沢撫子",
            Actors = [new CharacterActorRef { Name = "たかはし智秋", BangumiId = "4604" }],
        });
        game.Characters.Add(new GalgameCharacter
        {
            Name = "桜木このは",
            Actors = [new CharacterActorRef { Name = "Other", BangumiId = "9999" }],
        });

        List<GalgameCharacter> voiced = MetadataLinkHelper.GetVoicedCharactersInGame(game, staff);

        Assert.That(voiced.Select(c => c.Name), Is.EqualTo(new[] { "愛沢撫子" }));
    }
}
