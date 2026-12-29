using System.Collections.ObjectModel;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.Test.Services;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class MetadataComplementHelperTest
{
    [Test]
    public void IsMissingText_TreatsDefaultAndDashAsMissing()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MetadataComplementHelper.IsMissingText(null), Is.True);
            Assert.That(MetadataComplementHelper.IsMissingText(""), Is.True);
            Assert.That(MetadataComplementHelper.IsMissingText("   "), Is.True);
            Assert.That(MetadataComplementHelper.IsMissingText("-"), Is.True);
            Assert.That(MetadataComplementHelper.IsMissingText(Galgame.DefaultString), Is.True);
            Assert.That(MetadataComplementHelper.IsMissingText("YU-RIS"), Is.False);
            Assert.That(MetadataComplementHelper.NormalizePersonName("青野・クーデルハイツ・鈴蘭"),
                Is.EqualTo(MetadataComplementHelper.NormalizePersonName("青野クーデルハイツ 鈴蘭")));
            Assert.That(MetadataComplementHelper.NormalizePersonName("A·B•C･D"),
                Is.EqualTo("abcd"));
            Assert.That(MetadataComplementHelper.NormalizePersonName("・・・"), Is.Null);
        });
    }

    [Test]
    public void MergeMissingGameInfo_FillsMissingRespectsLocksAndKeepsPrimaryTags()
    {
        Galgame target = new("PrimaryGame")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "100"),
            Engine = Galgame.DefaultString,
            ExpectedPlayTime = Galgame.DefaultString,
            ChineseName = new LockableProperty<string>("LockedCN") { IsLock = true },
            Description = "Bangumi summary",
            Tags = new LockableProperty<ObservableCollection<string>>(["纯爱"]),
        };

        Galgame secondary = new("SecondaryGame")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "200"),
            Engine = "YU-RIS",
            ExpectedPlayTime = "10h",
            ChineseName = "ShouldNotOverrideLocked",
            Description = "English VNDB summary",
            Developer = "DevName",
            ReleaseDate = new DateTime(2024, 5, 1),
            Rating = 8.2f,
            Tags = new LockableProperty<ObservableCollection<string>>(["Romance"]),
            RelatedGames = [new RelatedGameRef { Name = "FD", BangumiId = "101" }],
        };

        int merged = MetadataComplementHelper.MergeMissingGameInfo(target, secondary);

        Assert.Multiple(() =>
        {
            Assert.That(merged, Is.GreaterThanOrEqualTo(5));
            Assert.That(target.Ids[(int)RssType.Bangumi], Is.EqualTo("100"));
            Assert.That(target.Ids[(int)RssType.Vndb], Is.EqualTo("200"));
            Assert.That(target.Engine.Value, Is.EqualTo("YU-RIS"));
            Assert.That(target.ExpectedPlayTime.Value, Is.EqualTo("10h"));
            Assert.That(target.ChineseName.Value, Is.EqualTo("LockedCN"));
            Assert.That(target.Description.Value, Is.EqualTo("Bangumi summary"));
            Assert.That(target.Developer.Value, Is.EqualTo("DevName"));
            Assert.That(target.ReleaseDate.Value, Is.EqualTo(new DateTime(2024, 5, 1)));
            Assert.That(target.Rating.Value, Is.EqualTo(8.2f));
            Assert.That(target.Tags.Value, Is.EqualTo(new[] { "纯爱" }));
            Assert.That(target.RelatedGames, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void MatchCharacters_PrefersIdThenUniqueNormalizedNameAndSkipsAmbiguous()
    {
        GalgameCharacter pById = new()
        {
            Name = "DifferentName",
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "10"),
        };
        GalgameCharacter sById = new()
        {
            Name = "Other",
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "c10"),
        };
        GalgameCharacter pUnique = new() { Name = "読丸 千代里" };
        GalgameCharacter sUnique = new() { Name = "読丸千代里" };
        GalgameCharacter pDot = new() { Name = "青野クーデルハイツ 鈴蘭" };
        GalgameCharacter sDot = new() { Name = "青野・クーデルハイツ・鈴蘭" };
        GalgameCharacter pDup1 = new() { Name = "モブ" };
        GalgameCharacter pDup2 = new() { Name = "モブ" };
        GalgameCharacter sDup = new() { Name = "モブ" };

        List<(GalgameCharacter Primary, GalgameCharacter Secondary)> matched =
            MetadataComplementHelper.MatchCharacters([pById, pUnique, pDot, pDup1, pDup2], [sById, sUnique, sDot, sDup]);

        Assert.That(matched, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            Assert.That(matched[0].Primary, Is.SameAs(pById));
            Assert.That(matched[0].Secondary, Is.SameAs(sById));
            Assert.That(matched[1].Primary, Is.SameAs(pUnique));
            Assert.That(matched[1].Secondary, Is.SameAs(sUnique));
            Assert.That(matched[2].Primary, Is.SameAs(pDot));
            Assert.That(matched[2].Secondary, Is.SameAs(sDot));
        });
    }

    [Test]
    public void MergeMissingCharacter_FillsMissingWithoutOverwritingRealValues()
    {
        GalgameCharacter target = new()
        {
            Name = "Heroine",
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "22632"),
            Height = "-",
            Weight = string.Empty,
            BWH = "B88/W58/H86",
            BloodType = Galgame.DefaultString,
            Summary = "Existing bio",
            Gender = Gender.Unknown,
        };
        GalgameCharacter secondary = new()
        {
            Name = "Heroine",
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "555"),
            Height = "156cm",
            Weight = "45kg",
            BWH = "B90(E)/W60/H88",
            BloodType = "B",
            Summary = "English bio",
            Gender = Gender.Female,
            BirthMon = 1,
            BirthDay = 2,
            BirthYear = 2005,
            BirthDate = "1月2日",
            ImageUrl = "https://t.vndb.org/ch/55/555.jpg",
        };

        (bool changed, bool needsImage) = MetadataComplementHelper.MergeMissingCharacter(target, secondary);

        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.True);
            Assert.That(needsImage, Is.True);
            Assert.That(target.Ids[(int)RssType.Bangumi], Is.EqualTo("22632"));
            Assert.That(target.Ids[(int)RssType.Vndb], Is.EqualTo("555"));
            Assert.That(target.Height, Is.EqualTo("156cm"));
            Assert.That(target.Weight, Is.EqualTo("45kg"));
            Assert.That(target.BWH, Is.EqualTo("B88/W58/H86"));
            Assert.That(target.BloodType, Is.EqualTo("B"));
            Assert.That(target.Summary, Is.EqualTo("Existing bio"));
            Assert.That(target.Gender, Is.EqualTo(Gender.Female));
            Assert.That(target.BirthMon, Is.EqualTo(1));
            Assert.That(target.BirthDay, Is.EqualTo(2));
            Assert.That(target.BirthYear, Is.EqualTo(2005));
            Assert.That(target.BirthDate, Is.EqualTo("1月2日"));
        });
    }

    [Test]
    public void MapVndbCharacter_HandlesMissingFieldsAndShortArraysWithoutDashPlaceholders()
    {
        VndbCharacter empty = new()
        {
            Id = "c42",
            Original = "NoStats",
            Birthday = [5],
            Sex = ["f"],
        };
        GalgameCharacter mappedEmpty = VndbPhraser.MapVndbCharacter(empty);

        Assert.Multiple(() =>
        {
            Assert.That(mappedEmpty.Ids[(int)RssType.Vndb], Is.EqualTo("42"));
            Assert.That(mappedEmpty.Height, Is.Null);
            Assert.That(mappedEmpty.Weight, Is.Null);
            Assert.That(mappedEmpty.BWH, Is.Null);
            Assert.That(mappedEmpty.BloodType, Is.Null);
            Assert.That(mappedEmpty.BirthMon, Is.Null);
            Assert.That(mappedEmpty.BirthDay, Is.Null);
            Assert.That(mappedEmpty.BirthDate, Is.Null);
            Assert.That(mappedEmpty.Gender, Is.EqualTo(Gender.Unknown));
            Assert.That(mappedEmpty.Relation, Is.Empty);
        });

        VndbCharacter full = new()
        {
            Id = "c99",
            Original = "読丸千代里",
            Birthday = [1, 2],
            Sex = ["f", "f"],
            Height = 134,
            Weight = 32,
            Bust = 67,
            Waist = 47,
            Hips = 68,
            Cup = "AA",
            BloodType = "b",
            Vns = [new VndbVn { Id = "v100", Role = VndbVn.VndbRole.Main }],
        };
        GalgameCharacter mappedFull = VndbPhraser.MapVndbCharacter(full, "v100");

        Assert.Multiple(() =>
        {
            Assert.That(mappedFull.Ids[(int)RssType.Vndb], Is.EqualTo("99"));
            Assert.That(mappedFull.Height, Is.EqualTo("134cm"));
            Assert.That(mappedFull.Weight, Is.EqualTo("32kg"));
            Assert.That(mappedFull.BWH, Is.EqualTo("B67(AA)/W47/H68"));
            Assert.That(mappedFull.BloodType, Is.EqualTo("B"));
            Assert.That(mappedFull.BirthMon, Is.EqualTo(1));
            Assert.That(mappedFull.BirthDay, Is.EqualTo(2));
            Assert.That(mappedFull.BirthDate, Is.EqualTo("1月2日"));
            Assert.That(mappedFull.Gender, Is.EqualTo(Gender.Female));
            Assert.That(mappedFull.Relation, Is.EqualTo("主角"));
        });
    }

    [Test]
    public async Task VndbPhraser_GetVnCharactersByGameIdAsync_RetriesTransientSslFailure()
    {
        int calls = 0;
        Mock<IVndbApi> vndbApi = new();
        vndbApi.Setup(x => x.GetVnCharacterAsync(It.IsAny<VndbQuery>())).Returns(() =>
        {
            calls++;
            if (calls == 1)
                throw new HttpRequestException("The SSL connection could not be established");
            return Task.FromResult(new VndbResponse<VndbCharacter>
            {
                Results =
                [
                    new VndbCharacter
                    {
                        Id = "c41358",
                        Original = "青野・クーデルハイツ・鈴蘭",
                        Birthday = [5, 2],
                        Height = 143,
                        BloodType = "o",
                        Sex = ["f", "f"],
                    },
                ],
            });
        });
        VndbPhraser phraser = new(vndbApi.Object);

        List<GalgameCharacter> result = await phraser.GetVnCharactersByGameIdAsync("859");

        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].Ids[(int)RssType.Vndb], Is.EqualTo("41358"));
            Assert.That(result[0].BirthDate, Is.EqualTo("5月2日"));
        });
    }

    [Test]
    public async Task VndbPhraser_GetVnCharactersByGameIdAsync_DoesNotRetryBadRequest()
    {
        int calls = 0;
        Mock<IVndbApi> vndbApi = new();
        vndbApi.Setup(x => x.GetVnCharacterAsync(It.IsAny<VndbQuery>())).Returns(() =>
        {
            calls++;
            throw new HttpRequestException("bad request", null, System.Net.HttpStatusCode.BadRequest);
        });
        VndbPhraser phraser = new(vndbApi.Object);

        List<GalgameCharacter> result = await phraser.GetVnCharactersByGameIdAsync("859");

        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(result, Is.Empty);
        });
    }

    [Test]
    public void MatchStaffIdFromCandidates_RequiresUniqueMatchAcrossAliases()
    {
        Staff staff = new()
        {
            JapaneseName = "小野涼子",
            Aliases = ["五行なずな"],
        };

        string? unique = MetadataComplementHelper.MatchStaffIdFromCandidates(staff,
        [
            ("s100", ["Gogyou Nazuna", "五行 なずな"]),
            ("s200", ["Other Person"]),
        ]);
        Assert.That(unique, Is.EqualTo("s100"));

        string? ambiguous = MetadataComplementHelper.MatchStaffIdFromCandidates(staff,
        [
            ("s100", ["小野涼子"]),
            ("s101", ["五行なずな"]),
        ]);
        Assert.That(ambiguous, Is.Null);
    }
}

[TestFixture]
public class StaffServiceComplementTest : ServiceTestBase
{
    [Test]
    public async Task StaffService_ComplementFromVndbPreservesBirthDateAndBindsVndbId()
    {
        Mock<IVndbApi> vndbApi = new();
        vndbApi.Setup(x => x.GetVisualNovelAsync(It.IsAny<VndbQuery>())).ReturnsAsync(new VndbResponse<VndbVn>
        {
            Results =
            [
                new VndbVn
                {
                    Id = "v100",
                    Va =
                    [
                        new VnVa
                        {
                            Staff = new VndbStaff
                            {
                                Id = "s321",
                                Name = "Ono Ryouko",
                                Original = "小野涼子",
                            },
                        },
                    ],
                },
            ],
        });
        vndbApi.Setup(x => x.GetStaffAsync(It.IsAny<VndbQuery>())).ReturnsAsync(new VndbResponse<VndbStaff>
        {
            Results =
            [
                new VndbStaff
                {
                    Id = "s321",
                    Name = "Ono Ryouko",
                    Original = "小野涼子",
                    Gender = "f",
                    Description = "VNDB biography",
                },
            ],
        });
        VndbPhraser vndbPhraser = new(vndbApi.Object);

        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Vndb] = vndbPhraser,
        });

        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object,
            Settings, InfoService.Object);
        await service.InitAsync();

        Galgame game = new("Sample")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "100"),
        };
        Staff staff = new()
        {
            JapaneseName = "小野涼子",
            BirthDate = new DateTime(1977, 6, 22),
            Gender = Gender.Unknown,
        };
        staff.Ids[(int)RssType.Bangumi] = "1173";
        staff.AddGame(game, [Career.Seiyu]);

        bool changed = await service.ComplementStaffFromSecondaryAsync(staff, RssType.Bangumi);

        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.True);
            Assert.That(staff.Ids[(int)RssType.Bangumi], Is.EqualTo("1173"));
            Assert.That(staff.Ids[(int)RssType.Vndb], Is.EqualTo("s321"));
            Assert.That(staff.BirthDate, Is.EqualTo(new DateTime(1977, 6, 22)));
            Assert.That(staff.Gender, Is.EqualTo(Gender.Female));
            Assert.That(staff.Description, Is.EqualTo("VNDB biography"));
            Assert.That(staff.EnglishName, Is.EqualTo("Ono Ryouko"));
        });
    }

    [Test]
    public async Task StaffService_PrimaryRefreshFromVndbDoesNotEraseExistingBirthDate()
    {
        Mock<IGalInfoPhraser> phraser = new();
        phraser.As<IGalStaffParser>().Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ReturnsAsync(new Staff
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "s321"),
            EnglishName = "Ono Ryouko",
            Gender = Gender.Female,
            Description = "VNDB bio",
            BirthDate = null,
        });
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Vndb] = phraser.Object,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object,
            Settings, InfoService.Object);
        await service.InitAsync();

        Staff staff = new()
        {
            JapaneseName = "小野涼子",
            BirthDate = new DateTime(1977, 6, 22),
            Aliases = ["五行なずな"],
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "1173"),
        };
        staff.Ids = ExternalWebsiteHelper.SetId(staff.Ids, RssType.Vndb, "s321");

        StaffParseStatus status = await service.ParseStaffWithResultAsync(staff, RssType.Vndb);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StaffParseStatus.Success));
            Assert.That(staff.BirthDate, Is.EqualTo(new DateTime(1977, 6, 22)));
            Assert.That(staff.Aliases, Is.EqualTo(new[] { "五行なずな" }));
            Assert.That(staff.EnglishName, Is.EqualTo("Ono Ryouko"));
            Assert.That(staff.Description, Is.EqualTo("VNDB bio"));
        });
    }
}
