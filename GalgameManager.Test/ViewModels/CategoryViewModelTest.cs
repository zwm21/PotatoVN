using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using Microsoft.UI.Xaml.Navigation;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class CategoryViewModelTest
{
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IFilterService> _filterService = null!;
    private Mock<ICategoryService> _categoryService = null!;
    private Mock<IStaffService> _staffService = null!;
    private Mock<ILocalSettingsService> _localSettingsService = null!;
    private CategoryViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _navigationService = new Mock<INavigationService>();
        _filterService = new Mock<IFilterService>();
        _categoryService = new Mock<ICategoryService>();
        _staffService = new Mock<IStaffService>();
        _localSettingsService = new Mock<ILocalSettingsService>();
        _localSettingsService.Setup(x => x.SaveSettingAsync(
                It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>(), It.IsAny<bool>(),
                It.IsAny<List<Newtonsoft.Json.JsonConverter>?>(), It.IsAny<bool>()))
            .Returns(Task.CompletedTask);
        _viewModel = new CategoryViewModel(
            _categoryService.Object,
            _navigationService.Object,
            _localSettingsService.Object,
            _filterService.Object,
            _staffService.Object);
    }

    [Test]
    public void ItemClick_StaffOpensDetailInsteadOfGameList()
    {
        Staff staff = new() { JapaneseName = "画师" };
        Category category = new("画师") { Id = staff.Id };
        _staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);

        _viewModel.ItemClickCommand.Execute(category);

        _navigationService.Verify(x => x.NavigateTo(
            typeof(StaffViewModel).FullName!,
            It.IsAny<object>(),
            false, ""), Times.Once);
        _navigationService.Verify(x => x.NavigateTo(
            typeof(HomeViewModel).FullName!,
            It.IsAny<object?>(),
            It.IsAny<bool>(),
            It.IsAny<string>()), Times.Never);
        _filterService.Verify(x => x.ClearFilters(), Times.Never);
    }

    [Test]
    public void ItemClick_DeveloperOpensProducerDetail()
    {
        Category category = new("制作公司");
        _categoryService.Setup(x => x.IsInCategoryGroup(category, Enums.CategoryGroupType.Developer)).Returns(true);

        _viewModel.ItemClickCommand.Execute(category);

        _navigationService.Verify(x => x.NavigateTo(
            typeof(ProducerViewModel).FullName!,
            It.Is<Category>(parameter => ReferenceEquals(parameter, category)),
            false, ""), Times.Once);
        _navigationService.Verify(x => x.NavigateTo(
            typeof(HomeViewModel).FullName!,
            It.IsAny<object?>(),
            It.IsAny<bool>(),
            It.IsAny<string>()), Times.Never);
    }

    [Test]
    public void ItemClick_OtherCategoryKeepsGameListBehavior()
    {
        Category category = new("自定义分类");

        _viewModel.ItemClickCommand.Execute(category);

        _filterService.Verify(x => x.ClearFilters(), Times.Once);
        _filterService.Verify(x => x.AddFilter(It.Is<CategoryFilter>(filter => ReferenceEquals(filter.Category, category))),
            Times.Once);
        _navigationService.Verify(x => x.NavigateTo(
            typeof(HomeViewModel).FullName!, null, false, ""), Times.Once);
    }

    [Test]
    public void ViewRelatedGames_StaffCreatesStaffFilter()
    {
        Staff staff = new() { JapaneseName = "画师" };
        Category category = new("画师") { Id = staff.Id };
        _staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);
        _categoryService.Setup(x => x.IsVirtualCategory(category)).Returns(true);
        _categoryService.Setup(x => x.IsInCategoryGroup(category, Enums.CategoryGroupType.Staff)).Returns(true);

        _viewModel.ViewRelatedGamesCommand.Execute(category);

        _filterService.Verify(x => x.ClearFilters(), Times.Once);
        _filterService.Verify(x => x.AddFilter(It.Is<StaffFilter>(filter => ReferenceEquals(filter.Staff, staff))),
            Times.Once);
        _navigationService.Verify(x => x.NavigateTo(
            typeof(HomeViewModel).FullName!, null, false, ""), Times.Once);
    }

    [Test]
    public void SelectedCategoryGroup_SeiyuIsReadOnlyStaffLikeGroup()
    {
        CategoryGroup seiyuGroup = new("声优", CategoryGroupType.Seiyu);

        _viewModel.SelectedCategoryGroup = seiyuGroup;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsStaffGroup, Is.True);
            Assert.That(_viewModel.CanViewRelatedGames, Is.True);
            Assert.That(_viewModel.CanAddCategory, Is.False);
            Assert.That(_viewModel.CanCombineCategory, Is.False);
            Assert.That(_viewModel.CanDeleteCategory, Is.False);
            Assert.That(_viewModel.CanEditCategory, Is.False);
        });
    }

    [Test]
    public void ViewRelatedGames_SeiyuCreatesStaffFilter()
    {
        CategoryGroup seiyuGroup = new("声优", CategoryGroupType.Seiyu);
        _viewModel.SelectedCategoryGroup = seiyuGroup;
        Staff staff = new() { JapaneseName = "声优" };
        Category category = new("声优") { Id = staff.Id };
        _staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);

        _viewModel.ViewRelatedGamesCommand.Execute(category);

        _filterService.Verify(x => x.AddFilter(It.Is<StaffFilter>(filter => ReferenceEquals(filter.Staff, staff))),
            Times.Once);
    }

    [Test]
    public async Task SelectedCategoryGroup_SwitchingTracksHistoryAndTryGoBackRestoresOrder()
    {
        CategoryGroup statusGroup = new("状态", CategoryGroupType.Status);
        CategoryGroup devGroup = new("开发商", CategoryGroupType.Developer);
        CategoryGroup tagGroup = new("标签", CategoryGroupType.Tag);
        _categoryService.SetupGet(x => x.StatusGroup).Returns(statusGroup);
        _categoryService.Setup(x => x.GetCategoryGroupsAsync())
            .ReturnsAsync([statusGroup, devGroup, tagGroup]);

        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.New);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCategoryGroup, Is.SameAs(statusGroup));
            Assert.That(_viewModel.CanGoBack, Is.False);
        });

        _viewModel.SelectedCategoryGroup = devGroup;
        _viewModel.SelectedCategoryGroup = tagGroup;
        Assert.That(_viewModel.CanGoBack, Is.True);

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCategoryGroup, Is.SameAs(devGroup));
            Assert.That(_viewModel.CanGoBack, Is.True);
        });

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCategoryGroup, Is.SameAs(statusGroup));
            Assert.That(_viewModel.CanGoBack, Is.False);
            Assert.That(_viewModel.TryGoBack(), Is.False);
        });
    }

    [Test]
    public async Task OnNavigatedTo_BackModePreservesHistoryWhileNewModeClearsIt()
    {
        CategoryGroup statusGroup = new("状态", CategoryGroupType.Status);
        CategoryGroup devGroup = new("开发商", CategoryGroupType.Developer);
        CategoryGroup tagGroup = new("标签", CategoryGroupType.Tag);
        _categoryService.SetupGet(x => x.StatusGroup).Returns(statusGroup);
        _categoryService.Setup(x => x.GetCategoryGroupsAsync())
            .ReturnsAsync([statusGroup, devGroup, tagGroup]);

        await _viewModel.OnNavigatedToAsync(devGroup, NavigationMode.New);
        _viewModel.SelectedCategoryGroup = tagGroup;
        _viewModel.OnNavigatedFrom();

        // 返回分类页时 Frame 仍携带最初的导航参数 devGroup，不能覆盖用户在页面内切换后的 tagGroup
        await _viewModel.OnNavigatedToAsync(devGroup, NavigationMode.Back);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCategoryGroup, Is.SameAs(tagGroup));
            Assert.That(_viewModel.CanGoBack, Is.True);
        });

        // 经侧边栏新进入分类页应清空上一次访问残留的页内历史
        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.New);
        Assert.That(_viewModel.CanGoBack, Is.False);
    }

    [Test]
    public async Task Search_CompiledQuery_MatchesLiveApplySearchKey_AndExternalRefreshFallsBackLive()
    {
        CategoryGroup group = new("状态", CategoryGroupType.Status);
        Category chinese = new("中文 分类") { Id = Guid.NewGuid() };
        Category tagged = new("タグTag") { Id = Guid.NewGuid() };
        Category english = new("missing name") { Id = Guid.NewGuid() };
        foreach (Category category in new[] { chinese, tagged, english })
        {
            category.GalgamesX.Add(new Galgame(category.Name));
            group.Categories.Add(category);
        }
        _categoryService.SetupGet(x => x.StatusGroup).Returns(group);
        _categoryService.Setup(x => x.GetCategoryGroupsAsync()).ReturnsAsync([group]);
        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.New);

        foreach (string key in new[] { string.Empty, "中文", "Tag", "missing", "zhongwen", "NoSuchCategory" })
        {
            _viewModel.SearchKey = key;
            _viewModel.SearchCommand.Execute(key);
            string[] expected = group.Categories
                .Where(category => !_viewModel.HideEmptyCategories || category.GalgamesX.Count > 0)
                .Where(category => category.ApplySearchKey(key))
                .Select(category => category.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            string[] actual = _viewModel.Source.Cast<Category>()
                .Select(category => category.Name)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.That(actual, Is.EqualTo(expected), $"compiled category search mismatch for key '{key}'");
        }

        // 外部直接 Source.RefreshFilter() 时未持有 CompiledQuery，应回退到实时 ApplySearchKey
        _viewModel.SearchKey = "Tag";
        _viewModel.Source.RefreshFilter();
        string[] liveExpected = group.Categories
            .Where(category => !_viewModel.HideEmptyCategories || category.GalgamesX.Count > 0)
            .Where(category => category.ApplySearchKey("Tag"))
            .Select(category => category.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        string[] liveActual = _viewModel.Source.Cast<Category>()
            .Select(category => category.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        Assert.That(liveActual, Is.EqualTo(liveExpected));
    }

    [Test]
    public async Task OnNavigatedTo_UnchangedGroup_DoesNotRebuildSourceItems()
    {
        CategoryGroup group = new("状态", CategoryGroupType.Status);
        Category category = new("在玩") { Id = Guid.NewGuid() };
        category.GalgamesX.Add(new Galgame("Game"));
        group.Categories.Add(category);
        _categoryService.SetupGet(x => x.StatusGroup).Returns(group);
        _categoryService.Setup(x => x.GetCategoryGroupsAsync()).ReturnsAsync([group]);

        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.New);
        var sourceItems = (System.Collections.ObjectModel.ObservableCollection<Category>)_viewModel.Source.Source;
        var collectionChangedCount = 0;
        sourceItems.CollectionChanged += (_, _) => collectionChangedCount++;

        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.Back);

        Assert.That(collectionChangedCount, Is.Zero);
    }

    [Test]
    public async Task TryGoBack_SkipsDeletedCategoryGroup()
    {
        CategoryGroup statusGroup = new("状态", CategoryGroupType.Status);
        CategoryGroup customGroup = new("自定义", CategoryGroupType.Custom);
        CategoryGroup tagGroup = new("标签", CategoryGroupType.Tag);
        List<CategoryGroup> groups = [statusGroup, customGroup, tagGroup];
        _categoryService.SetupGet(x => x.StatusGroup).Returns(statusGroup);
        _categoryService.Setup(x => x.GetCategoryGroupsAsync()).ReturnsAsync(() => [.. groups]);

        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.New);
        _viewModel.SelectedCategoryGroup = customGroup;
        _viewModel.SelectedCategoryGroup = tagGroup;

        groups.Remove(customGroup);
        await _viewModel.OnNavigatedToAsync(null!, NavigationMode.Back);

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedCategoryGroup, Is.SameAs(statusGroup));
            Assert.That(_viewModel.CanGoBack, Is.False);
        });
    }
}
