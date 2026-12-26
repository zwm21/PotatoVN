using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI.Collections;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class HomeViewModelFilterTest : ServiceTestBase
{
    [Test]
    public async Task ClearAllFilters_UnchecksFiltersAndSelectedPlayStatus_NotifiesOnceAndKeepsVirtualGameFilter()
    {
        Mock<IStaffService> staffService = new();
        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IJumpListService> jumpListService = new();
        CategoryGroup statusGroup = new("状态", CategoryGroupType.Status);
        Category statusCategory = new("在玩");
        statusGroup.Categories.Add(statusCategory);
        categoryService.SetupGet(service => service.StatusGroup).Returns(statusGroup);

        GalgameCollectionService galgameService = new(Settings, jumpListService.Object, sourceService.Object,
            InfoService.Object, BgTaskService.Object, new WeakReferenceMessenger());
        FilterService filterService = new(Settings, () => staffService.Object, () => categoryService.Object,
            () => sourceService.Object, () => galgameService);
        await filterService.InitAsync();
        Assert.That(filterService.GetFilters().OfType<VirtualGameFilter>().Count(), Is.EqualTo(1));

        HomeViewModel viewModel = new(new Mock<INavigationService>().Object, galgameService, Settings, filterService,
            InfoService.Object, BgTaskService.Object, categoryService.Object, sourceService.Object,
            new WeakReferenceMessenger());

        ObservableCollection<HomeViewModelFilter> tagFilters = [];
        viewModel.TagFilters = CreateView(tagFilters);
        viewModel.DeveloperFilters = CreateView([]);
        viewModel.EngineFilters = CreateView([]);
        viewModel.SourceFilters = CreateView([]);
        viewModel.CategoryFilters = CreateView([]);
        viewModel.PlayStatusFilters = CreateView([]);

        for (var i = 0; i < 5; i++)
        {
            HomeViewModelFilter filter = new(new TagFilter($"tag{i}"), i, filterService, Settings, false);
            tagFilters.Add(filter);
            filter.IsChecked = true;
        }
        HomeViewModelFilter statusFilter = new(new CategoryFilter(statusCategory), 0, filterService, Settings, false);
        viewModel.SelectedPlayStatus = statusFilter;
        await FilterClickCounter.Pending;
        Assert.That(filterService.GetFilters().Count, Is.EqualTo(7));

        int changedCount = 0;
        filterService.OnFilterChanged += () => changedCount++;

        viewModel.ClearAllFiltersCommand.Execute(null);
        await FilterClickCounter.Pending;

        Assert.Multiple(() =>
        {
            Assert.That(changedCount, Is.EqualTo(1));
            Assert.That(tagFilters.All(filter => filter.IsChecked is false), Is.True);
            Assert.That(viewModel.SelectedPlayStatus, Is.Null);
            Assert.That(filterService.GetFilters(), Has.Count.EqualTo(1));
            Assert.That(filterService.GetFilters()[0], Is.InstanceOf<VirtualGameFilter>());
        });
    }

    [Test]
    public void PanelSearches_CompiledQuery_MatchesLiveContainX()
    {
        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IFilterService> filterService = new();
        filterService.Setup(service => service.GetFilters()).Returns(new ObservableCollection<FilterBase>());
        GalgameCollectionService galgameService = new(Settings, new Mock<IJumpListService>().Object,
            sourceService.Object, InfoService.Object, BgTaskService.Object, new WeakReferenceMessenger());
        HomeViewModel viewModel = new(new Mock<INavigationService>().Object, galgameService, Settings,
            filterService.Object, InfoService.Object, BgTaskService.Object, categoryService.Object,
            sourceService.Object, new WeakReferenceMessenger());

        ObservableCollection<HomeViewModelFilter> tagFilters = [];
        ObservableCollection<HomeViewModelFilter> developerFilters = [];
        ObservableCollection<HomeViewModelFilter> engineFilters = [];
        ObservableCollection<HomeViewModelFilter> categoryFilters = [];
        viewModel.TagFilters = CreateView(tagFilters);
        viewModel.DeveloperFilters = CreateView(developerFilters);
        viewModel.EngineFilters = CreateView(engineFilters);
        viewModel.CategoryFilters = CreateView(categoryFilters);
        AddFilters(tagFilters, filterService.Object, new TagFilter("标签甲"), new TagFilter("Tag_One"),
            new TagFilter("标签乙"));
        AddFilters(developerFilters, filterService.Object, new CategoryFilter(new Category("Developer 甲")),
            new CategoryFilter(new Category("Developer 乙")));
        AddFilters(engineFilters, filterService.Object, new CategoryFilter(new Category("Engine Alpha")),
            new CategoryFilter(new Category("Engine Beta")));
        AddFilters(categoryFilters, filterService.Object, new CategoryFilter(new Category("自定义 分类 甲")),
            new CategoryFilter(new Category("Custom 乙")));

        viewModel.ConfigureTagFilter();
        viewModel.ConfigureDeveloperFilter();
        viewModel.ConfigureEngineFilter();
        viewModel.ConfigureCategoryFilter();

        AssertPanelSearch(viewModel.TagFilters, tagFilters, "标签甲",
            key => viewModel.TagFilterSearchKey = key, () => viewModel.SearchTagFilterCommand.Execute(null));
        AssertPanelSearch(viewModel.DeveloperFilters, developerFilters, "甲",
            key => viewModel.DeveloperFilterSearchKey = key,
            () => viewModel.SearchDeveloperFilterCommand.Execute(null));
        AssertPanelSearch(viewModel.EngineFilters, engineFilters, "Alpha",
            key => viewModel.EngineFilterSearchKey = key, () => viewModel.SearchEngineFilterCommand.Execute(null));
        AssertPanelSearch(viewModel.CategoryFilters, categoryFilters, "自定义",
            key => viewModel.CategoryFilterSearchKey = key,
            () => viewModel.SearchCategoryFilterCommand.Execute(null));
    }

    private static void AddFilters(ObservableCollection<HomeViewModelFilter> source,
        IFilterService filterService, params FilterBase[] filters)
    {
        for (var i = 0; i < filters.Length; i++)
            source.Add(new HomeViewModelFilter(filters[i], i, filterService, null!, false));
    }

    private static AdvancedCollectionView CreateView(ObservableCollection<HomeViewModelFilter> source)
    {
        AdvancedCollectionView view = new();
        view.Source = source;
        return view;
    }

    private static void AssertPanelSearch(AdvancedCollectionView view,
        ObservableCollection<HomeViewModelFilter> source, string sampleKey,
        Action<string> setSearchKey, Action search)
    {
        string[] allTitles = source.Select(filter => filter.Title).ToArray();
        foreach (string key in new[] { string.Empty, sampleKey, "NoSuchFilter" })
        {
            setSearchKey(key);
            search();
            string[] expected = allTitles
                .Where(title => title.ContainX(key))
                .OrderBy(title => title, StringComparer.Ordinal)
                .ToArray();
            string[] actual = view.Cast<HomeViewModelFilter>()
                .Select(filter => filter.Title)
                .OrderBy(title => title, StringComparer.Ordinal)
                .ToArray();
            Assert.That(actual, Is.EqualTo(expected), $"compiled search mismatch for key '{key}'");
        }

        setSearchKey(sampleKey);
        view.RefreshFilter();
        string[] liveExpected = allTitles
            .Where(title => title.ContainX(sampleKey))
            .OrderBy(title => title, StringComparer.Ordinal)
            .ToArray();
        string[] liveActual = view.Cast<HomeViewModelFilter>()
            .Select(filter => filter.Title)
            .OrderBy(title => title, StringComparer.Ordinal)
            .ToArray();
        Assert.That(liveActual, Is.EqualTo(liveExpected), $"live refresh mismatch for key '{sampleKey}'");
    }
}
