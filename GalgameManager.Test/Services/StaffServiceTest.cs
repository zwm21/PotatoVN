using GalgameManager.Contracts.Phrase;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Services;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class StaffServiceTest : ServiceTestBase
{
    [Test]
    public void GalgameMutated_RefreshesStaffOnlyForMetadataAdditionOrGameInfoParse()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>())).ReturnsAsync([]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        _ = new StaffService(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        Galgame game = new("测试游戏");

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Images, GalgameChangeOrigin.Parser,
                GameParseType.HeaderImage));

        staffParser.Verify(x => x.GetStaffsAsync(It.IsAny<Galgame>()), Times.Never);

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Added | GalgameChangeKind.Metadata,
                GalgameChangeOrigin.LocalOperation));

        staffParser.Verify(x => x.GetStaffsAsync(game), Times.Once);

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));

        staffParser.Verify(x => x.GetStaffsAsync(game), Times.Exactly(2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task GalgameMutated_FetchesStaffDetailsOnlyWhenDownloadStaffsEnabled(bool downloadStaffs)
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>()))
            .ReturnsAsync([new StaffRelation { JapaneseName = "テストスタッフ" }]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, downloadStaffs);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings,
            InfoService.Object);
        await service.InitAsync();
        var staffChanged = false;
        service.OnGameStaffChanged += _ => staffChanged = true;
        Galgame game = new("测试游戏");

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));

        await WaitUntilAsync(() => staffChanged, "staff list was not refreshed");
        Assert.That(service.GetStaffs(game), Has.Count.EqualTo(1));
        BgTaskService.Verify(x => x.AddBgTask(It.IsAny<GetStaffFromRssTask>()),
            downloadStaffs ? Times.Once() : Times.Never());
    }

    [Test]
    public async Task Save_PersistsManagedImageAsRelative()
    {
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings,
            InfoService.Object);
        await service.InitAsync();
        Staff staff = new() { JapaneseName = "Staff" };
        staff.ImagePath = Path.Combine(AppStoragePaths.LocalDataPath, "Images", "staff.jpg");

        service.Save(staff, false);

        Staff? stored = Settings.Database.GetCollection<Staff>("staff").FindById(staff.Id);
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.ImagePath, Is.EqualTo("Images/staff.jpg"));
    }

    [Test]
    public async Task ParseStaffAsync_MergesIdsWithoutWipingOtherSources()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        Staff parsed = new() { JapaneseName = "テスト" };
        parsed.Ids[(int)RssType.Bangumi] = "1173";
        staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ReturnsAsync(parsed);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Staff staff = new() { JapaneseName = "テスト" };
        staff.Ids[(int)RssType.Vndb] = "s123";
        staff.Ids[(int)RssType.Bangumi] = "100";

        await service.ParseStaffAsync(staff, RssType.Bangumi);

        Assert.Multiple(() =>
        {
            Assert.That(staff.Ids[(int)RssType.Vndb], Is.EqualTo("s123"));
            Assert.That(staff.Ids[(int)RssType.Bangumi], Is.EqualTo("1173"));
        });
    }

    [Test]
    public async Task RefreshGameStaffAsync_MergesNewSourceIdIntoExistingStaff()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        StaffRelation incoming = new() { JapaneseName = "共通スタッフ" };
        incoming.Ids[(int)RssType.Vndb] = "s456";
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>())).ReturnsAsync([incoming]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, false);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Staff existing = new() { JapaneseName = "共通スタッフ" };
        existing.Ids[(int)RssType.Bangumi] = "1173";
        service.Save(existing, false);

        Galgame game = new("测试游戏");
        var staffChanged = false;
        service.OnGameStaffChanged += _ => staffChanged = true;
        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));

        await WaitUntilAsync(() => staffChanged, "staff list was not refreshed");
        Assert.Multiple(() =>
        {
            Assert.That(existing.Ids[(int)RssType.Bangumi], Is.EqualTo("1173"));
            Assert.That(existing.Ids[(int)RssType.Vndb], Is.EqualTo("s456"));
        });
    }

    [TestCase(RssType.Mixed)]
    [TestCase(RssType.Ymgal)]
    [TestCase(RssType.None)]
    public async Task RefreshGameStaffAsync_LegacyRssType_PrefersVndbWhenOnlyVndbIdPresent(RssType legacyType)
    {
        Mock<IGalInfoPhraser> bgmPhraser = new();
        Mock<IGalStaffParser> bgmStaff = bgmPhraser.As<IGalStaffParser>();
        bgmStaff.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>())).ReturnsAsync([]);
        Mock<IGalInfoPhraser> vndbPhraser = new();
        Mock<IGalStaffParser> vndbStaff = vndbPhraser.As<IGalStaffParser>();
        vndbStaff.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>())).ReturnsAsync([]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = bgmPhraser.Object,
            [(int)RssType.Vndb] = vndbPhraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, false);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Galgame game = new("测试游戏") { RssType = legacyType };
        game.Ids[(int)RssType.Vndb] = "123";
        var staffChanged = false;
        service.OnGameStaffChanged += _ => staffChanged = true;

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));

        await WaitUntilAsync(() => staffChanged, "staff list was not refreshed");
        vndbStaff.Verify(x => x.GetStaffsAsync(game), Times.Once);
        bgmStaff.Verify(x => x.GetStaffsAsync(It.IsAny<Galgame>()), Times.Never);
    }
}
