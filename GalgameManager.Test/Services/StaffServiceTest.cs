using System.Net;
using System.Net.Sockets;
using System.Text;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Services;
using Microsoft.UI.Xaml.Controls;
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

    [Test]
    public async Task GetStaffFromRssTask_AfterExitRejectsEnqueueAndRefreshCreatesReplacement()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>()))
            .ReturnsAsync([new StaffRelation { JapaneseName = "テストスタッフ" }]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, true);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        GetStaffFromRssTask exitedTask = new(service);
        await exitedTask.Run();
        Assert.That(exitedTask.TryAddStaff(new Staff(), RssType.Bangumi), Is.False);

        BgTaskService.Setup(x => x.GetBgTask<GetStaffFromRssTask>(string.Empty)).Returns(exitedTask);
        GetStaffFromRssTask? replacementTask = null;
        BgTaskService.Setup(x => x.AddBgTask(It.IsAny<BgTaskBase>()))
            .Callback<BgTaskBase>(task =>
            {
                if (task is GetStaffFromRssTask staffTask) replacementTask = staffTask;
            })
            .Returns(Task.CompletedTask);
        Galgame game = new("测试游戏");

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));

        await WaitUntilAsync(() => replacementTask is not null, "replacement staff task was not created");
        Assert.Multiple(() =>
        {
            Assert.That(replacementTask, Is.Not.SameAs(exitedTask));
            Assert.That(replacementTask!.Queue, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ParseStaffAsync_WhenImageDownloadFails_PreservesExistingImagePathAndLogsWarning()
    {
        using LoopbackImageServer server = new(null, 404);
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        Staff parsed = new()
        {
            JapaneseName = "更新後",
            Description = "updated",
            ImageUrl = server.Url,
        };
        staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ReturnsAsync(parsed);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        string originalImagePath = Path.Combine(TestDir, "original.jpg");
        Staff staff = new()
        {
            JapaneseName = "更新前",
            Description = "original",
            ImagePath = originalImagePath,
        };

        StaffParseStatus status = await service.ParseStaffWithResultAsync(staff, RssType.Bangumi);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StaffParseStatus.ImageDownloadFailed));
            Assert.That(staff.ImagePath, Is.EqualTo(originalImagePath));
            Assert.That(staff.Description, Is.EqualTo("updated"));
            Assert.That(staff.ImageUrl, Is.EqualTo(server.Url));
        });
        InfoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains("更新前") && message.Contains(server.Url) &&
            message.Contains("Failed to download staff image"))), Times.Once);
    }

    [Test]
    public async Task ParseStaffAsync_WhenSourceHasNoImage_CachesForAutomaticRefreshButAllowsManualRefresh()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        Staff parsed = new() { JapaneseName = "無画像スタッフ", Description = "updated" };
        staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ReturnsAsync(parsed);
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>()))
            .ReturnsAsync([new StaffRelation { JapaneseName = "無画像スタッフ" }]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, true);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Staff staff = new() { JapaneseName = "無画像スタッフ" };
        service.Save(staff, false);

        StaffParseStatus status = await service.ParseStaffWithResultAsync(staff, RssType.Bangumi);
        Assert.That(status, Is.EqualTo(StaffParseStatus.Success));
        bool staffChanged = false;
        service.OnGameStaffChanged += _ => staffChanged = true;
        Galgame game = new("测试游戏");
        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));
        await WaitUntilAsync(() => staffChanged, "staff list was not refreshed");

        BgTaskService.Verify(x => x.AddBgTask(It.IsAny<GetStaffFromRssTask>()), Times.Never);
        staffParser.Verify(x => x.GetStaffAsync(staff), Times.Once);
        InfoService.Verify(x => x.Log(InfoBarSeverity.Informational, It.Is<string>(message =>
            message.Contains("has no image"))), Times.Once);

        await service.ParseStaffAsync(staff, RssType.Bangumi);

        staffParser.Verify(x => x.GetStaffAsync(staff), Times.Exactly(2));
    }

    [Test]
    public async Task ParseStaffWithResultAsync_WhenSourceReturnsImageAfterNoImage_RemovesCacheForAutomaticRetry()
    {
        using LoopbackImageServer server = new(null, 404);
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.SetupSequence(x => x.GetStaffAsync(It.IsAny<Staff>()))
            .ReturnsAsync(new Staff { JapaneseName = "画像追加スタッフ", Description = "no image" })
            .ReturnsAsync(new Staff
            {
                JapaneseName = "画像追加スタッフ",
                Description = "image",
                ImageUrl = server.Url,
            });
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>()))
            .ReturnsAsync([new StaffRelation { JapaneseName = "画像追加スタッフ" }]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, true);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Staff staff = new() { JapaneseName = "画像追加スタッフ" };
        service.Save(staff, false);

        StaffParseStatus firstStatus = await service.ParseStaffWithResultAsync(staff, RssType.Bangumi);
        StaffParseStatus secondStatus = await service.ParseStaffWithResultAsync(staff, RssType.Bangumi);

        Assert.Multiple(() =>
        {
            Assert.That(firstStatus, Is.EqualTo(StaffParseStatus.Success));
            Assert.That(secondStatus, Is.EqualTo(StaffParseStatus.ImageDownloadFailed));
            Assert.That(staff.ImagePath, Is.Null);
        });

        bool staffChanged = false;
        service.OnGameStaffChanged += _ => staffChanged = true;
        Galgame game = new("测试游戏");
        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.Parser,
                GameParseType.GameInfo));
        await WaitUntilAsync(() => staffChanged, "staff list was not refreshed");

        BgTaskService.Verify(x => x.AddBgTask(It.IsAny<GetStaffFromRssTask>()), Times.Once);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ParseStaffAsync_WhenDetailsFail_DownloadsKnownImageWithoutOverwritingOtherFields(bool throws)
    {
        using LoopbackImageServer server = new([0xFF, 0xD8, 0xFF, 0xD9]);
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        if (throws)
            staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ThrowsAsync(new HttpRequestException("test"));
        else
            staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ReturnsAsync((Staff?)null);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Staff staff = new()
        {
            JapaneseName = "元の名前",
            Description = "keep",
            ImageUrl = server.Url,
        };
        staff.Ids[(int)RssType.Bangumi] = "1173";
        staff.Career.Add(Career.Writer);

        StaffParseStatus status = await service.ParseStaffWithResultAsync(staff, RssType.Bangumi);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StaffParseStatus.DetailsFailed));
            Assert.That(staff.ImagePath, Is.Not.Null);
            Assert.That(File.Exists(staff.ImagePath), Is.True);
            Assert.That(staff.JapaneseName, Is.EqualTo("元の名前"));
            Assert.That(staff.Description, Is.EqualTo("keep"));
            Assert.That(staff.Ids[(int)RssType.Bangumi], Is.EqualTo("1173"));
            Assert.That(staff.Career, Is.EqualTo(new[] { Career.Writer }));
        });
        InfoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains("Failed to get staff details") || message.Contains("No staff details returned"))),
            Times.Once);
    }

    [Test]
    public async Task ParseStaffAsync_WhenDetailsAndFallbackDownloadFail_PreservesExistingFields()
    {
        using LoopbackImageServer server = new(null, 404);
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>())).ThrowsAsync(new HttpRequestException("test"));
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Staff staff = new()
        {
            JapaneseName = "元の名前",
            Description = "keep",
            ImageUrl = server.Url,
        };
        staff.Ids[(int)RssType.Vndb] = "s123";
        staff.Career.Add(Career.Painter);

        StaffParseStatus status = await service.ParseStaffWithResultAsync(staff, RssType.Bangumi);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(StaffParseStatus.DetailsFailed));
            Assert.That(staff.ImagePath, Is.Null);
            Assert.That(staff.JapaneseName, Is.EqualTo("元の名前"));
            Assert.That(staff.Description, Is.EqualTo("keep"));
            Assert.That(staff.Ids[(int)RssType.Vndb], Is.EqualTo("s123"));
            Assert.That(staff.Career, Is.EqualTo(new[] { Career.Painter }));
        });
        InfoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains(server.Url) && message.Contains("Failed to download staff image"))), Times.Once);
    }

    [Test]
    public async Task ParseStaffAsync_WhenFetchSucceeds_MarksAutoFetchStatusAndSaves()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>()))
            .ReturnsAsync([new StaffRelation { JapaneseName = "テストスタッフ" }]);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        await Settings.SaveSettingAsync(KeyValues.DownloadStaffs, false);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Galgame game = new("测试游戏");

        await service.ParseStaffAsync(game);

        Assert.Multiple(() =>
        {
            Assert.That(game.AutoFetchStatus.Staff, Is.True);
            Assert.That(service.GetStaffs(game), Has.Count.EqualTo(1));
        });
        GalgameCollectionService.Verify(x => x.SaveGalgameAsync(game), Times.Once);
    }

    [Test]
    public async Task ParseStaffAsync_WhenFetchThrowsHttpRequestException_DoesNotMarkFetchedAndLogsWarning()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffsAsync(It.IsAny<Galgame>()))
            .ThrowsAsync(new HttpRequestException("boom"));
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Galgame game = new("测试游戏");

        await service.ParseStaffAsync(game);

        Assert.That(game.AutoFetchStatus.Staff, Is.False);
        GalgameCollectionService.Verify(x => x.SaveGalgameAsync(It.IsAny<Galgame>()), Times.Never);
        InfoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains("Failed to refresh staffs") && message.Contains(game.Uuid.ToString()))), Times.Once);
    }

    [Test]
    public async Task ParseStaffAsync_WhenVndbFetchFails_KeepsExistingStaffAndDoesNotMarkFetched()
    {
        Mock<IVndbApi> vndbApi = new();
        vndbApi.Setup(x => x.GetVisualNovelAsync(It.IsAny<VndbQuery>()))
            .ThrowsAsync(new HttpRequestException("boom"));
        VndbPhraser vndbPhraser = new(vndbApi.Object);
        GalgameCollectionService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Vndb] = vndbPhraser,
        });
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings, InfoService.Object);
        await service.InitAsync();
        Galgame game = new("测试游戏") { RssType = RssType.Vndb };
        game.Ids[(int)RssType.Vndb] = "v123";
        Staff existing = new() { JapaneseName = "既存スタッフ" };
        existing.AddGame(game, [Career.Writer]);
        service.Save(existing, false);

        await service.ParseStaffAsync(game);

        Assert.Multiple(() =>
        {
            Assert.That(game.AutoFetchStatus.Staff, Is.False);
            Assert.That(service.GetStaffs(game), Has.Count.EqualTo(1));
        });
        GalgameCollectionService.Verify(x => x.SaveGalgameAsync(It.IsAny<Galgame>()), Times.Never);
        InfoService.Verify(x => x.Log(InfoBarSeverity.Warning, It.Is<string>(message =>
            message.Contains("Failed to refresh staffs") && message.Contains(game.Uuid.ToString()))), Times.Once);
    }

    private sealed class LoopbackImageServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task _serverTask;

        public string Url { get; }

        public LoopbackImageServer(byte[]? content = null, int statusCode = 200)
        {
            _listener.Start();
            int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Url = $"http://127.0.0.1:{port}/avatar-{Guid.NewGuid():N}.jpg";
            _serverTask = Task.Run(async () =>
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync();
                using NetworkStream stream = client.GetStream();
                using StreamReader reader = new(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }

                byte[] body = content ?? [];
                string headers = $"HTTP/1.1 {statusCode} Test\r\n" +
                                 $"Content-Length: {body.Length}\r\n" +
                                 "Content-Type: image/jpeg\r\n" +
                                 "Connection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(headers));
                if (body.Length > 0) await stream.WriteAsync(body);
            });
        }

        public void Dispose()
        {
            _listener.Stop();
            try
            {
                _serverTask.GetAwaiter().GetResult();
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
