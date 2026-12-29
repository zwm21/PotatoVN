using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.Views.GalgamePagePanel;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ExternalVirtualGameHelperTest
{
    [Test]
    public void CreateVirtualGameFromExternal_HandlesBgmOnlyVndbOnlyAndBoth()
    {
        Galgame bgmOnly = ExternalVirtualGameHelper.CreateVirtualGameFromExternal(
            new ExternalGameWorkRef("原名", "中文名", "12345", null));
        Assert.Multiple(() =>
        {
            Assert.That(bgmOnly.Name.Value, Is.EqualTo("中文名"));
            Assert.That(bgmOnly.OriginalName.Value, Is.EqualTo("原名"));
            Assert.That(bgmOnly.Ids[(int)RssType.Bangumi], Is.EqualTo("12345"));
            Assert.That(bgmOnly.Ids[(int)RssType.Vndb], Is.Null);
            Assert.That(bgmOnly.RssType, Is.EqualTo(RssType.Bangumi));
            Assert.That(bgmOnly.PlayType, Is.EqualTo(PlayType.WantToPlay));
            Assert.That(bgmOnly.IsLocalGame, Is.False);
        });

        Galgame vndbOnly = ExternalVirtualGameHelper.CreateVirtualGameFromExternal(
            new ExternalGameWorkRef("Sample VN", null, null, "v678"));
        Assert.Multiple(() =>
        {
            Assert.That(vndbOnly.Name.Value, Is.EqualTo("Sample VN"));
            Assert.That(vndbOnly.Ids[(int)RssType.Bangumi], Is.Null);
            Assert.That(vndbOnly.Ids[(int)RssType.Vndb], Is.EqualTo("678"));
            Assert.That(vndbOnly.RssType, Is.EqualTo(RssType.Vndb));
            Assert.That(vndbOnly.PlayType, Is.EqualTo(PlayType.WantToPlay));
        });

        Galgame both = ExternalVirtualGameHelper.CreateVirtualGameFromExternal(
            new ExternalGameWorkRef("Dual", "双源", "999", "v888"));
        Assert.Multiple(() =>
        {
            Assert.That(both.Ids[(int)RssType.Bangumi], Is.EqualTo("999"));
            Assert.That(both.Ids[(int)RssType.Vndb], Is.EqualTo("888"));
            Assert.That(both.RssType, Is.EqualTo(RssType.Bangumi));
        });
    }

    [Test]
    public async Task AddOrFindVirtualGameAsync_ReturnsExistingWithoutDuplicateAdd()
    {
        Galgame existing = new("InLibrary")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "2001"),
        };
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame> { existing });
        Mock<IInfoService> infoService = new();

        Galgame? callbackGame = null;
        AddVirtualGameResult result = await ExternalVirtualGameHelper.AddOrFindVirtualGameAsync(
            gameService.Object,
            infoService.Object,
            new ExternalGameWorkRef("InLibrary", null, "2001", null),
            onGameAvailable: g => callbackGame = g);

        Assert.Multiple(() =>
        {
            Assert.That(result.Created, Is.False);
            Assert.That(result.AlreadyInLibrary, Is.True);
            Assert.That(result.Game, Is.SameAs(existing));
            Assert.That(callbackGame, Is.SameAs(existing));
        });
        gameService.Verify(x => x.AddVirtualGalgameAsync(It.IsAny<Galgame>(), It.IsAny<GalgameChangeOrigin>()), Times.Never);
    }

    [Test]
    public async Task AddOrFindVirtualGameAsync_DeduplicatesConcurrentAdds()
    {
        ObservableCollection<Galgame> games = [];
        TaskCompletionSource addGate = new();
        int addCount = 0;

        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(games);
        gameService.Setup(x => x.AddVirtualGalgameAsync(It.IsAny<Galgame>(), It.IsAny<GalgameChangeOrigin>()))
            .Returns(async (Galgame g, GalgameChangeOrigin _) =>
            {
                Interlocked.Increment(ref addCount);
                await addGate.Task;
                games.Add(g);
            });
        gameService.Setup(x => x.TryParseGalInfoAsync(It.IsAny<Galgame>(), It.IsAny<RssType>(), It.IsAny<GameParseType>()))
            .ReturnsAsync(true);

        ExternalGameWorkRef work = new("ConcurrentGame", null, "2002", null);
        Task<AddVirtualGameResult> first = ExternalVirtualGameHelper.AddOrFindVirtualGameAsync(gameService.Object, null, work);
        Task<AddVirtualGameResult> second = ExternalVirtualGameHelper.AddOrFindVirtualGameAsync(gameService.Object, null, work);
        addGate.SetResult();

        AddVirtualGameResult[] results = await Task.WhenAll(first, second);
        Assert.Multiple(() =>
        {
            Assert.That(addCount, Is.EqualTo(1));
            Assert.That(results.Count(r => r.Created), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AddOrFindVirtualGameAsync_KeepsVirtualGameAndWarnsWhenParseFails()
    {
        ObservableCollection<Galgame> games = [];
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(games);
        gameService.Setup(x => x.AddVirtualGalgameAsync(It.IsAny<Galgame>(), It.IsAny<GalgameChangeOrigin>()))
            .Callback<Galgame, GalgameChangeOrigin>((g, _) => games.Add(g))
            .Returns(Task.CompletedTask);
        gameService.Setup(x => x.TryParseGalInfoAsync(It.IsAny<Galgame>(), It.IsAny<RssType>(), It.IsAny<GameParseType>()))
            .ReturnsAsync(false);
        Mock<IInfoService> infoService = new();

        AddVirtualGameResult result = await ExternalVirtualGameHelper.AddOrFindVirtualGameAsync(
            gameService.Object,
            infoService.Object,
            new ExternalGameWorkRef("FlakyGame", null, "2003", null));

        Assert.Multiple(() =>
        {
            Assert.That(result.Created, Is.True);
            Assert.That(result.MetadataFailed, Is.True);
            Assert.That(games, Has.Count.EqualTo(1));
            Assert.That(games[0].PlayType, Is.EqualTo(PlayType.WantToPlay));
            Assert.That(games[0].Ids[(int)RssType.Bangumi], Is.EqualTo("2003"));
        });
        infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
    }

    [Test]
    public void ObservableCardModels_UpdateInPlaceAndPreserveFallbackCoverUntilDownloaded()
    {
        Galgame virtualShell = new("NewVirtual");

        StaffExternalGameWork staffWork = new("3001", "Orig", "中文", null, "开发", null)
        {
            ResolvedImageUrl = "C:/cache/bgm_3001.jpg",
        };
        List<string> staffProps = [];
        staffWork.PropertyChanged += (_, e) => staffProps.Add(e.PropertyName ?? string.Empty);
        staffWork.LocalGame = virtualShell;
        Assert.Multiple(() =>
        {
            Assert.That(staffWork.IsInLibrary, Is.True);
            Assert.That(staffWork.CanAddAsVirtualGame, Is.False);
            Assert.That(staffWork.CardOpacity, Is.EqualTo(1.0));
            Assert.That(staffWork.CoverSource, Is.EqualTo("C:/cache/bgm_3001.jpg"));
            Assert.That(staffProps, Does.Contain(nameof(StaffExternalGameWork.IsInLibrary)));
            Assert.That(staffProps, Does.Contain(nameof(StaffExternalGameWork.CardOpacity)));
        });

        GameRelationCardItem relItem = new(
            new RelatedGameRef { Name = "FD", BangumiId = "3002", ImageUrl = "https://lain.bgm.tv/fd.jpg" },
            null);
        relItem.LocalGame = virtualShell;
        Assert.Multiple(() =>
        {
            Assert.That(relItem.IsInLibrary, Is.True);
            Assert.That(relItem.CanAddAsVirtualGame, Is.False);
            Assert.That(relItem.CoverSource, Is.EqualTo("https://lain.bgm.tv/fd.jpg"));
        });

        CharacterAppearanceItem appItem = new(
            "FD", "中文FD", "主角", "https://lain.bgm.tv/app.jpg", null, null, "3003", null);
        appItem.LocalGame = virtualShell;
        Assert.Multiple(() =>
        {
            Assert.That(appItem.IsInLibrary, Is.True);
            Assert.That(appItem.CanAddAsVirtualGame, Is.False);
            Assert.That(appItem.CoverSource, Is.EqualTo("https://lain.bgm.tv/app.jpg"));
        });
    }
}
