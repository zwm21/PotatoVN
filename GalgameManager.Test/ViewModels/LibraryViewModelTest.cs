using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Models;
using GalgameManager.Models.Sources;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Navigation;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class LibraryViewModelTest : ServiceTestBase
{
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IGalgameSourceCollectionService> _galSourceService = null!;
    private Mock<ISourceScanResultService> _scanResultService = null!;
    private ObservableCollection<GalgameSourceBase> _sources = null!;
    private GalgameFolderSource _rootSource = null!;
    private GalgameFolderSource _childSource = null!;
    private GalgameFolderSource _otherSource = null!;

    [SetUp]
    public void SetUp()
    {
        LibraryViewModel.ResetRememberedSourceForTest();
        _navigationService = new Mock<INavigationService>();
        _galSourceService = new Mock<IGalgameSourceCollectionService>();
        _scanResultService = new Mock<ISourceScanResultService>();

        _rootSource = new GalgameFolderSource(CreateDir("Root"));
        _childSource = new GalgameFolderSource(CreateDir("Root/Child"))
        {
            ParentSource = _rootSource
        };
        _rootSource.SubSources.Add(_childSource);
        _otherSource = new GalgameFolderSource(CreateDir("Other"));

        _sources = [_rootSource, _childSource, _otherSource];
        _galSourceService.Setup(x => x.GetGalgameSources()).Returns(_sources);
    }

    private LibraryViewModel CreateViewModel() => new(
        _navigationService.Object,
        _galSourceService.Object,
        InfoService.Object,
        BgTaskService.Object,
        GalgameCollectionService.Object,
        Settings,
        _scanResultService.Object);

    [Test]
    public void TryGoBack_ClimbsParentSourcesAndRaisesCanGoBackChanged()
    {
        LibraryViewModel vm = CreateViewModel();
        int canGoBackChangedCount = 0;
        vm.CanGoBackChanged += (_, _) => canGoBackChangedCount++;

        vm.OnNavigatedTo(null!, NavigationMode.New);
        Assert.That(vm.CanGoBack, Is.False);

        vm.NavigateToCommand.Execute(_rootSource);
        vm.NavigateToCommand.Execute(_childSource);
        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentSource, Is.SameAs(_childSource));
            Assert.That(vm.CanGoBack, Is.True);
        });

        Assert.That(vm.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentSource, Is.SameAs(_rootSource));
            Assert.That(vm.CanGoBack, Is.True);
        });

        Assert.That(vm.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentSource, Is.Null);
            Assert.That(vm.CanGoBack, Is.False);
            Assert.That(vm.TryGoBack(), Is.False);
            Assert.That(canGoBackChangedCount, Is.EqualTo(4));
        });

        vm.OnNavigatedFrom();
    }

    [Test]
    public void OnNavigatedTo_NewModeWithExplicitTargetIgnoresRememberedSource_WhileBackModeRestoresIt()
    {
        LibraryViewModel vm = CreateViewModel();
        vm.OnNavigatedTo(null!, NavigationMode.New);
        vm.NavigateToCommand.Execute(_childSource);
        vm.OnNavigatedFrom();

        // 外部显式导航到 _otherSource（正向新导航）时，不能被上次记忆的 _childSource 覆盖
        vm.OnNavigatedTo(_otherSource, NavigationMode.New);
        Assert.That(vm.CurrentSource, Is.SameAs(_otherSource));

        // 停留在 _childSource 时进入游戏详情，再 Back 回到 LibraryViewModel（参数是 _rootSource）应恢复到 _childSource
        vm.NavigateToCommand.Execute(_childSource);
        vm.OnNavigatedFrom();
        vm.OnNavigatedTo(_rootSource, NavigationMode.Back);
        Assert.That(vm.CurrentSource, Is.SameAs(_childSource));

        vm.OnNavigatedFrom();
    }

    [Test]
    public void OnNavigatedTo_ReusesSourceInstanceAndSkipsRebuildWhenUnchanged()
    {
        LibraryViewModel vm = CreateViewModel();
        vm.OnNavigatedTo(null!, NavigationMode.New);
        var firstSource = vm.Source;
        int firstTick = vm.AnimateTick;
        vm.SearchKey = "NoSuchSource";
        vm.SearchCommand.Execute("NoSuchSource");
        Assert.That(vm.Source.Count, Is.Zero);

        vm.OnNavigatedFrom();
        vm.OnNavigatedTo(null!, NavigationMode.New);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Source, Is.SameAs(firstSource));
            Assert.That(vm.AnimateTick, Is.EqualTo(firstTick));
        });
        vm.OnNavigatedFrom();
    }

    [Test]
    public void OnNavigatedTo_SubdirectoryReturn_SkipsRebuildAndRestoresCurrentSource()
    {
        LibraryViewModel vm = CreateViewModel();
        vm.OnNavigatedTo(null!, NavigationMode.New);
        vm.NavigateToCommand.Execute(_childSource);
        int tick = vm.AnimateTick;

        vm.OnNavigatedFrom();
        vm.OnNavigatedTo(null!, NavigationMode.Back);

        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentSource, Is.SameAs(_childSource));
            Assert.That(vm.AnimateTick, Is.EqualTo(tick));
        });
        vm.OnNavigatedFrom();
    }

    [Test]
    public void OnNavigatedTo_SubdirectoryReturn_RebuildsWhenGamesChanged()
    {
        LibraryViewModel vm = CreateViewModel();
        vm.OnNavigatedTo(null!, NavigationMode.New);
        vm.NavigateToCommand.Execute(_childSource);
        int tick = vm.AnimateTick;

        vm.OnNavigatedFrom();
        Galgame newGame = new("新增游戏");
        _childSource.Galgames.Add(new GalgameAndPath(newGame, CreateDir("Root/Child/NewGame"), _childSource));
        vm.OnNavigatedTo(null!, NavigationMode.Back);

        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentSource, Is.SameAs(_childSource));
            Assert.That(vm.AnimateTick, Is.EqualTo(tick + 1));
            Assert.That(vm.Galgames.Cast<Galgame>(), Is.EqualTo(new[] { newGame }));
        });
        vm.OnNavigatedFrom();
    }

    [Test]
    public void OnNavigatedTo_RootReturn_RebuildsWhenSourcesChanged()
    {
        LibraryViewModel vm = CreateViewModel();
        vm.OnNavigatedTo(null!, NavigationMode.New);
        int tick = vm.AnimateTick;

        vm.OnNavigatedFrom();
        _sources.Add(new GalgameFolderSource(CreateDir("Added")));
        vm.OnNavigatedTo(null!, NavigationMode.New);

        Assert.That(vm.AnimateTick, Is.EqualTo(tick + 1));
        vm.OnNavigatedFrom();
    }

    [Test]
    public void Search_CompiledQuery_MatchesLiveApplySearchKey_AndExternalRefreshFallsBackLive()
    {
        LibraryViewModel vm = CreateViewModel();
        vm.OnNavigatedTo(null!, NavigationMode.New);

        Galgame chinese = new("中文游戏");
        Galgame tagged = new("タグGame");
        Galgame english = new("missing name");
        Galgame[] games = [chinese, tagged, english];
        vm.Source.Clear();
        foreach (Galgame game in games)
            vm.Source.Add(game);

        foreach (string key in new[] { string.Empty, "中文", "Tag", "missing", "zhongwen", "NoSuchGame" })
        {
            vm.SearchKey = key;
            vm.SearchCommand.Execute(key);
            string[] expected = games
                .Where(game => game.ApplySearchKey(key))
                .Select(game => game.Name.Value!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            string[] actual = vm.Source.Cast<Galgame>()
                .Select(game => game.Name.Value!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.That(actual, Is.EqualTo(expected), $"compiled library search mismatch for key '{key}'");
        }

        // 外部直接 Source.RefreshFilter() 时未持有 CompiledQuery，应回退到实时 ApplySearchKey
        vm.SearchKey = "Tag";
        vm.Source.RefreshFilter();
        string[] liveExpected = games
            .Where(game => game.ApplySearchKey("Tag"))
            .Select(game => game.Name.Value!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        string[] liveActual = vm.Source.Cast<Galgame>()
            .Select(game => game.Name.Value!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.That(liveActual, Is.EqualTo(liveExpected));

        vm.OnNavigatedFrom();
    }

    [TearDown]
    public void TearDown()
    {
        LibraryViewModel.ResetRememberedSourceForTest();
    }
}
