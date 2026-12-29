using System.Collections.ObjectModel;
using System.Collections.Specialized;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class ProducerViewModelTest
{
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IFilterService> _filterService = null!;
    private Mock<IInfoService> _infoService = null!;
    private ProducerViewModel _viewModel = null!;
    private string _tempCacheDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempCacheDir = Path.Combine(Path.GetTempPath(), $"pvn-producer-vm-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempCacheDir);
        _navigationService = new Mock<INavigationService>();
        _filterService = new Mock<IFilterService>();
        _infoService = new Mock<IInfoService>();
        _viewModel = new ProducerViewModel(_navigationService.Object, _filterService.Object,
            infoService: _infoService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
    }

    [TearDown]
    public void TearDown()
    {
        ExternalPersonWorksCache.ClearMemoryCache(_tempCacheDir);
        if (Directory.Exists(_tempCacheDir))
            Directory.Delete(_tempCacheDir, recursive: true);
    }

    [Test]
    public void OnNavigatedTo_UniqueCompanyLoadsDetailsAndSafeWebsite()
    {
        Category category = new("闇雲通信");

        _viewModel.OnNavigatedTo(category);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasProducerInfo, Is.True);
            Assert.That(_viewModel.DisplayName, Is.EqualTo("闇雲通信"));
            Assert.That(_viewModel.Description, Is.Not.Empty);
            Assert.That(_viewModel.HasWebsite, Is.True);
            Assert.That(_viewModel.WebsiteUri?.Scheme, Is.EqualTo("http"));
            Assert.That(_viewModel.CanOpenInVndb, Is.True);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/p1"));
        });
    }

    [Test]
    public void OnNavigatedTo_AmbiguousCompanyFallsBackToCategory()
    {
        Category category = new("flat");

        _viewModel.OnNavigatedTo(category);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasProducerInfo, Is.False);
            Assert.That(_viewModel.CanOpenInVndb, Is.False);
            Assert.That(_viewModel.VndbUri, Is.Null);
            Assert.That(_viewModel.DisplayName, Is.EqualTo("flat"));
            Assert.That(_viewModel.StatusMessage, Is.Not.Empty);
            Assert.That(_viewModel.Games, Is.SameAs(category.GalgamesX));
        });
    }

    [Test]
    public void NaviToHome_UsesCategoryFilter()
    {
        Category category = new("制作公司");
        _viewModel.OnNavigatedTo(category);

        _viewModel.NaviToHomeCommand.Execute(null);

        _filterService.Verify(x => x.ClearFilters(), Times.Once);
        _filterService.Verify(x => x.AddFilter(It.Is<CategoryFilter>(filter => ReferenceEquals(filter.Category, category))),
            Times.Once);
        _navigationService.Verify(x => x.NavigateTo(
            typeof(HomeViewModel).FullName!, null, false, ""), Times.Once);
    }

    [Test]
    public void OnNavigatedTo_StoredBangumiAndVndbShowsDropdown()
    {
        Category category = new("SMEE")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "7418"),
        };

        _viewModel.OnNavigatedTo(category);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/7418"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/p328"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.True);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public async Task ResolveMissingBangumiIdAsync_PersistsAndUpdatesCurrentCategory()
    {
        Mock<ICategoryService> categoryService = new();
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object,
            categoryService: categoryService.Object)
        {
            BangumiIdResolver = (_, _) => Task.FromResult<int?>(7418),
        };
        Category category = new("SMEE");
        viewModel.OnNavigatedTo(category);

        await viewModel.ResolveMissingBangumiIdAsync(category, viewModel.Producer);

        Assert.Multiple(() =>
        {
            Assert.That(category.Ids?[(int)RssType.Bangumi], Is.EqualTo("7418"));
            Assert.That(viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/7418"));
            Assert.That(viewModel.CanOpenInMultipleWebsites, Is.True);
        });
        categoryService.Verify(x => x.Save(category, null), Times.AtLeastOnce);
    }

    [Test]
    public async Task ResolveMissingBangumiIdAsync_DoesNotOverwriteUiAfterNavigatingAway()
    {
        TaskCompletionSource<int?> tcs = new();
        Mock<ICategoryService> categoryService = new();
        Category first = new("SMEE");
        Category second = new("ALcot");
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object,
            categoryService: categoryService.Object)
        {
            BangumiIdResolver = (category, _) =>
                ReferenceEquals(category, first) ? tcs.Task : Task.FromResult<int?>(null),
        };
        viewModel.OnNavigatedTo(first);
        viewModel.OnNavigatedTo(second);

        tcs.SetResult(7418);
        await Task.Delay(50);

        Assert.Multiple(() =>
        {
            Assert.That(first.Ids?[(int)RssType.Bangumi], Is.EqualTo("7418"));
            Assert.That(second.Ids?[(int)RssType.Bangumi], Is.Null);
            Assert.That(viewModel.Category, Is.SameAs(second));
            Assert.That(viewModel.BgmUri, Is.Null);
        });
    }

    [Test]
    public async Task ResolveMissingBangumiIdAsync_CachesMissWithinSession()
    {
        var calls = 0;
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object)
        {
            BangumiIdResolver = (_, _) =>
            {
                calls++;
                return Task.FromResult<int?>(null);
            },
        };
        Category category = new("不存在的公司");
        viewModel.Category = category;

        await viewModel.ResolveMissingBangumiIdAsync(category, null);
        await viewModel.ResolveMissingBangumiIdAsync(category, null);

        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void EditExternalIds_InitializesOnlyManualIdsWhenProducerFallbackExists()
    {
        Category category = new("SMEE");
        _viewModel.OnNavigatedTo(category);

        _viewModel.EditExternalIdsCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditingExternalIds, Is.True);
            Assert.That(_viewModel.EditableBangumiId, Is.Empty);
            Assert.That(_viewModel.EditableVndbId, Is.Empty);
            Assert.That(_viewModel.VndbId, Is.EqualTo("p328"));
            Assert.That(_viewModel.HasVndbProducerFallback, Is.True);
        });
    }

    [Test]
    public void SaveExternalIds_UnmatchedCompanyWithoutIdsCanBindAndPersist()
    {
        Mock<ICategoryService> categoryService = new();
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object,
            categoryService: categoryService.Object, infoService: _infoService.Object);
        Category category = new("flat");
        viewModel.OnNavigatedTo(category);
        viewModel.EditExternalIdsCommand.Execute(null);
        viewModel.EditableBangumiId = "https://chii.in/person/7418?tab=profile";
        viewModel.EditableVndbId = "https://vndb.org/P999#releases";

        viewModel.SaveExternalIdsCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(category.Ids?[(int)RssType.Bangumi], Is.EqualTo("7418"));
            Assert.That(category.Ids?[(int)RssType.Vndb], Is.EqualTo("p999"));
            Assert.That(viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/7418"));
            Assert.That(viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/p999"));
            Assert.That(viewModel.IsEditingExternalIds, Is.False);
        });
        categoryService.Verify(x => x.Save(category, null), Times.Once);
    }

    [Test]
    public void SaveExternalIds_EmptyInputsClearManualOverrideButKeepProducerFallback()
    {
        Mock<ICategoryService> categoryService = new();
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object,
            categoryService: categoryService.Object);
        Category category = new("SMEE")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "7418"),
        };
        category.Ids = ExternalWebsiteHelper.SetId(category.Ids, RssType.Vndb, "p999");
        viewModel.OnNavigatedTo(category);
        viewModel.EditExternalIdsCommand.Execute(null);
        viewModel.EditableBangumiId = string.Empty;
        viewModel.EditableVndbId = " ";

        viewModel.SaveExternalIdsCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(category.Ids?[(int)RssType.Bangumi], Is.Null);
            Assert.That(category.Ids?[(int)RssType.Vndb], Is.Null);
            Assert.That(viewModel.BgmUri, Is.Null);
            Assert.That(viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/p328"));
            Assert.That(viewModel.HasVndbProducerFallback, Is.True);
            Assert.That(viewModel.IsEditingExternalIds, Is.False);
        });
        categoryService.Verify(x => x.Save(category, null), Times.Once);
    }

    [Test]
    public void SaveExternalIds_InvalidInputKeepsEditingAndOldIdsAndReportsWarning()
    {
        Mock<ICategoryService> categoryService = new();
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object,
            categoryService: categoryService.Object, infoService: _infoService.Object);
        Category category = new("flat")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "7418"),
        };
        category.Ids = ExternalWebsiteHelper.SetId(category.Ids, RssType.Vndb, "p999");
        viewModel.OnNavigatedTo(category);
        viewModel.EditExternalIdsCommand.Execute(null);
        viewModel.EditableBangumiId = "https://bgm.tv/subject/7418";
        viewModel.EditableVndbId = "https://vndb.org/s999";

        viewModel.SaveExternalIdsCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(category.Ids?[(int)RssType.Bangumi], Is.EqualTo("7418"));
            Assert.That(category.Ids?[(int)RssType.Vndb], Is.EqualTo("p999"));
            Assert.That(viewModel.EditableBangumiId, Is.EqualTo("https://bgm.tv/subject/7418"));
            Assert.That(viewModel.EditableVndbId, Is.EqualTo("https://vndb.org/s999"));
            Assert.That(viewModel.IsEditingExternalIds, Is.True);
            Assert.That(viewModel.HasExternalIdError, Is.True);
        });
        categoryService.Verify(x => x.Save(It.IsAny<Category>(), It.IsAny<CategoryGroup>()), Times.Never);
        _infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
    }

    [Test]
    public async Task SaveExternalIds_ManualBangumiIdIsNotOverwrittenByPendingResolver()
    {
        Mock<ICategoryService> categoryService = new();
        ProducerViewModel viewModel = new(_navigationService.Object, _filterService.Object,
            categoryService: categoryService.Object);
        Category category = new("flat");
        viewModel.OnNavigatedTo(category);
        TaskCompletionSource<int?> resolverSource = new();
        viewModel.BangumiIdResolver = (_, _) => resolverSource.Task;
        Task resolution = viewModel.ResolveMissingBangumiIdAsync(category, viewModel.Producer);
        viewModel.EditExternalIdsCommand.Execute(null);
        viewModel.EditableBangumiId = "9999";
        viewModel.EditableVndbId = string.Empty;

        viewModel.SaveExternalIdsCommand.Execute(null);
        resolverSource.SetResult(7418);
        await resolution;

        Assert.Multiple(() =>
        {
            Assert.That(category.Ids?[(int)RssType.Bangumi], Is.EqualTo("9999"));
            Assert.That(viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/9999"));
        });
    }

    [Test]
    public void OnNavigatedTo_ResetsExternalIdEditingStateAndError()
    {
        Category first = new("flat");
        _viewModel.OnNavigatedTo(first);
        _viewModel.EditExternalIdsCommand.Execute(null);
        _viewModel.EditableBangumiId = "https://bgm.tv/subject/1";
        _viewModel.SaveExternalIdsCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditingExternalIds, Is.True);
            Assert.That(_viewModel.HasExternalIdError, Is.True);
        });

        _viewModel.OnNavigatedTo(new Category("flat"));

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditingExternalIds, Is.False);
            Assert.That(_viewModel.ExternalIdError, Is.Empty);
        });
    }

    private (ProducerViewModel ViewModel, Mock<IGalgameCollectionService> GameService, Mock<IBgmApi> BgmApi)
        CreateViewModelWithBgm(IEnumerable<Galgame>? localGames = null, Mock<ICategoryService>? categoryService = null)
    {
        Mock<IBgmApi> bgmApi = new();
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline test"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object);

        Mock<IGalgameCollectionService> gameService = new();
        ObservableCollection<Galgame> games = new(localGames ?? []);
        gameService.SetupGet(x => x.Galgames).Returns(games);
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });

        ProducerViewModel vm = new(
            new Mock<INavigationService>().Object,
            new Mock<IFilterService>().Object,
            gameService.Object,
            categoryService?.Object,
            new Mock<IInfoService>().Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
        return (vm, gameService, bgmApi);
    }

    private static async Task WaitForWorksLoadedAsync(ProducerViewModel vm)
    {
        for (int i = 0; i < 60 && vm.IsLoadingOtherWorks; i++)
            await Task.Delay(25);
    }

    [Test]
    public async Task LoadOtherWorks_FiltersGameTypeDeduplicatesRolesAndMarksInLibraryUnlinked()
    {
        Galgame linkedGame = new("LinkedGame") { Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "1001") };
        Galgame inLibUnlinked = new("InLibraryGame") { Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "1002") };
        Category category = new("TestSoft")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739001"),
        };
        category.GalgamesX.Add(linkedGame);

        var (vm, _, bgmApi) = CreateViewModelWithBgm([linkedGame, inLibUnlinked]);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739001)).ReturnsAsync(
        [
            new PersonSubjectDto { id = 1001, type = 4, name = "Linked", staff = "开发" },
            new PersonSubjectDto { id = 1002, type = 4, name = "InLib", staff = "开发" },
            new PersonSubjectDto { id = 1003, type = 4, name = "Unowned", staff = "开发" },
            new PersonSubjectDto { id = 1003, type = 4, name = "Unowned", staff = "发行" },
            new PersonSubjectDto { id = 1004, type = 2, name = "Anime", staff = "原作" },
        ]);

        vm.OnNavigatedTo(category);
        await WaitForWorksLoadedAsync(vm);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasOtherWorks, Is.True);
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(2));
            Assert.That(vm.VisibleOtherWorks[0].BangumiId, Is.EqualTo("1002"));
            Assert.That(vm.VisibleOtherWorks[0].IsInLibrary, Is.True);
            Assert.That(vm.VisibleOtherWorks[0].LocalGame, Is.SameAs(inLibUnlinked));
            Assert.That(vm.VisibleOtherWorks[0].CardOpacity, Is.EqualTo(1.0));
            Assert.That(vm.VisibleOtherWorks[1].BangumiId, Is.EqualTo("1003"));
            Assert.That(vm.VisibleOtherWorks[1].IsInLibrary, Is.False);
            Assert.That(vm.VisibleOtherWorks[1].CardOpacity, Is.EqualTo(0.58));
            Assert.That(vm.VisibleOtherWorks[1].DetailText, Is.EqualTo("开发、发行"));
        });
    }

    [Test]
    public async Task ShowMoreWorksAndShowAllWorks_AppendIncrementallyWithoutReset()
    {
        List<PersonSubjectDto> subjects = Enumerable.Range(1, 40)
            .Select(i => new PersonSubjectDto
            {
                id = 740000 + i,
                type = 4,
                name = $"Game{i}",
                staff = "开发",
            })
            .ToList();
        var (vm, _, bgmApi) = CreateViewModelWithBgm();
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739002)).ReturnsAsync(subjects);

        Category category = new("ManyWorks")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739002"),
        };
        vm.OnNavigatedTo(category);
        await WaitForWorksLoadedAsync(vm);

        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(12));
            Assert.That(vm.HasMoreOtherWorks, Is.True);
            Assert.That(vm.CanShowAllOtherWorks, Is.True);
        });

        StaffExternalGameWork[] initialSnapshot = vm.VisibleOtherWorks.ToArray();
        List<NotifyCollectionChangedAction> actions = [];
        vm.VisibleOtherWorks.CollectionChanged += (_, e) => actions.Add(e.Action);

        vm.ShowMoreWorksCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(36));
            Assert.That(vm.HasMoreOtherWorks, Is.True);
            Assert.That(vm.CanShowAllOtherWorks, Is.False);
            Assert.That(actions, Does.Not.Contain(NotifyCollectionChangedAction.Reset));
            for (int i = 0; i < initialSnapshot.Length; i++)
                Assert.That(vm.VisibleOtherWorks[i], Is.SameAs(initialSnapshot[i]));
        });

        StaffExternalGameWork[] expandedSnapshot = vm.VisibleOtherWorks.ToArray();
        vm.ShowAllWorksCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(40));
            Assert.That(vm.HasMoreOtherWorks, Is.False);
            Assert.That(vm.CanShowAllOtherWorks, Is.False);
            Assert.That(actions, Does.Not.Contain(NotifyCollectionChangedAction.Reset));
            for (int i = 0; i < expandedSnapshot.Length; i++)
                Assert.That(vm.VisibleOtherWorks[i], Is.SameAs(expandedSnapshot[i]));
        });
    }

    [Test]
    public async Task ResolveMissingBangumiIdAsync_TriggersLoadOtherWorks()
    {
        Mock<ICategoryService> categoryService = new();
        var (vm, _, bgmApi) = CreateViewModelWithBgm(categoryService: categoryService);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739003)).ReturnsAsync(
        [
            new PersonSubjectDto { id = 3001, type = 4, name = "ResolvedGame", staff = "开发" },
        ]);
        TaskCompletionSource<int?> resolverTcs = new();
        vm.BangumiIdResolver = (_, _) => resolverTcs.Task;

        Category category = new("ResolveSoft");
        vm.OnNavigatedTo(category);
        Task resolveTask = vm.ResolveMissingBangumiIdAsync(category, vm.Producer);
        resolverTcs.SetResult(739003);
        await resolveTask;
        await WaitForWorksLoadedAsync(vm);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasOtherWorks, Is.True);
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(1));
            Assert.That(vm.VisibleOtherWorks[0].BangumiId, Is.EqualTo("3001"));
        });
    }

    [Test]
    public async Task SaveExternalIds_ChangingBangumiIdReloadsAndClearingCollapses()
    {
        Mock<ICategoryService> categoryService = new();
        var (vm, _, bgmApi) = CreateViewModelWithBgm(categoryService: categoryService);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739004)).ReturnsAsync(
        [
            new PersonSubjectDto { id = 4001, type = 4, name = "FirstGame", staff = "开发" },
        ]);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739005)).ReturnsAsync(
        [
            new PersonSubjectDto { id = 5001, type = 4, name = "SecondGame", staff = "开发" },
        ]);

        Category category = new("SwitchSoft")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739004"),
        };
        vm.OnNavigatedTo(category);
        await WaitForWorksLoadedAsync(vm);
        Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "4001" }));

        vm.EditExternalIdsCommand.Execute(null);
        vm.EditableBangumiId = "739005";
        vm.EditableVndbId = string.Empty;
        vm.SaveExternalIdsCommand.Execute(null);
        await WaitForWorksLoadedAsync(vm);
        Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "5001" }));

        vm.EditExternalIdsCommand.Execute(null);
        vm.EditableBangumiId = string.Empty;
        vm.SaveExternalIdsCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasOtherWorks, Is.False);
            Assert.That(vm.VisibleOtherWorks, Is.Empty);
        });
    }

    [Test]
    public async Task LoadOtherWorks_FailedFetchDoesNotPoisonCache()
    {
        var (vm, _, bgmApi) = CreateViewModelWithBgm();
        int calls = 0;
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739006)).Returns(() =>
        {
            calls++;
            if (calls <= 2)
                throw new HttpRequestException("transient failure");
            return Task.FromResult<List<PersonSubjectDto>>(
            [
                new PersonSubjectDto { id = 6001, type = 4, name = "RecoveredGame", staff = "开发" },
            ]);
        });

        Category category = new("FlakySoft")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739006"),
        };
        vm.OnNavigatedTo(category);
        await WaitForWorksLoadedAsync(vm);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.True);
            Assert.That(calls, Is.EqualTo(2));
        });

        await vm.LoadOtherWorksAsync(category, forceRefresh: false);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasOtherWorks, Is.True);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "6001" }));
            Assert.That(calls, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task LoadOtherWorks_FreshDiskCacheLoadsOfflineWithoutNetworkCall()
    {
        Galgame localGame = new("LocalMatch") { Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "7002") };
        ExternalPersonWorksCache.Save(
            _tempCacheDir,
            ExternalPersonWorksKind.Company,
            739007,
            [],
            [
                new PersonSubjectDto { id = 7001, type = 4, name = "OfflineGame", staff = "开发" },
                new PersonSubjectDto { id = 7002, type = 4, name = "LocalMatch", staff = "开发" },
            ]);
        ExternalPersonWorksCache.ClearMemoryCache(_tempCacheDir);

        var (vm, _, bgmApi) = CreateViewModelWithBgm([localGame]);
        Category category = new("CachedSoft")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739007"),
        };
        vm.Category = category;

        await vm.LoadOtherWorksAsync(category, forceRefresh: false);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.HasOtherWorks, Is.True);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "7001", "7002" }));
            Assert.That(vm.VisibleOtherWorks[1].IsInLibrary, Is.True);
        });
        bgmApi.Verify(x => x.GetPersonSubjectsAsync(It.IsAny<int>()), Times.Never);
    }

    [Test]
    public async Task LoadOtherWorks_StaleDiskCacheDisplaysImmediatelyAndKeepsOldDataOnOfflineFailure()
    {
        ExternalPersonWorksCache.Save(
            _tempCacheDir,
            ExternalPersonWorksKind.Company,
            739008,
            [],
            [new PersonSubjectDto { id = 8001, type = 4, name = "StaleCachedGame", staff = "开发" }],
            DateTimeOffset.UtcNow - TimeSpan.FromDays(2));
        ExternalPersonWorksCache.ClearMemoryCache(_tempCacheDir);

        var (vm, _, bgmApi) = CreateViewModelWithBgm();
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739008)).ThrowsAsync(new HttpRequestException("offline"));
        Category category = new("StaleSoft")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739008"),
        };
        vm.Category = category;

        await vm.LoadOtherWorksAsync(category, forceRefresh: false);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.HasOtherWorks, Is.True);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "8001" }));
        });
        bgmApi.Verify(x => x.GetPersonSubjectsAsync(739008), Times.AtLeastOnce);
    }

    [Test]
    public async Task LoadOtherWorks_TimeoutFinishesQuicklyAndRetryRecovers()
    {
        Mock<IBgmApi> bgmApi = new();
        bool hang = true;
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(739009)).Returns(() =>
            hang
                ? new TaskCompletionSource<List<PersonSubjectDto>>().Task
                : Task.FromResult<List<PersonSubjectDto>>(
                [
                    new PersonSubjectDto { id = 9001, type = 4, name = "OnlineRecovered", staff = "开发" },
                ]));
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline test"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object)
        {
            PersonWorksTimeout = TimeSpan.FromMilliseconds(100),
        };
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });
        ProducerViewModel vm = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
            gameService.Object, infoService: _infoService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
        Category category = new("HangingSoft")
        {
            Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "739009"),
        };
        vm.Category = category;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await vm.LoadOtherWorksAsync(category, forceRefresh: false);
        sw.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(2000));
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.True);
        });

        hang = false;
        await vm.RetryLoadOtherWorksCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "9001" }));
        });
    }
}
