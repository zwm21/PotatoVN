using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class HomeViewModelNavigationTest : ServiceTestBase
{
    private Mock<IFilterService> _filterService = null!;
    private Mock<IGalgameSourceCollectionService> _sourceService = null!;
    private Mock<ICategoryService> _categoryService = null!;
    private GalgameCollectionService _galgameService = null!;
    private HomeViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _filterService = new Mock<IFilterService>();
        _filterService.Setup(service => service.GetFilters()).Returns(new ObservableCollection<FilterBase>());
        _filterService.Setup(service => service.ApplyFilters(It.IsAny<Galgame>())).Returns(true);
        _sourceService = new Mock<IGalgameSourceCollectionService>();
        _categoryService = new Mock<ICategoryService>();
        _galgameService = new GalgameCollectionService(Settings, new Mock<IJumpListService>().Object,
            _sourceService.Object, InfoService.Object, BgTaskService.Object, new WeakReferenceMessenger());
        _viewModel = new HomeViewModel(new Mock<INavigationService>().Object, _galgameService, Settings,
            _filterService.Object, InfoService.Object, BgTaskService.Object, _categoryService.Object,
            _sourceService.Object, new WeakReferenceMessenger());
    }

    [Test]
    public void OnNavigatedTo_DoesNotSaveSortSettings()
    {
        Settings.ClearTracking();

        _viewModel.OnNavigatedTo(null!);

        Assert.That(_viewModel.EventsSubscribed, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(Settings.SavedKeys, Does.Not.Contain(KeyValues.PrimarySortKey));
            Assert.That(Settings.SavedKeys, Does.Not.Contain(KeyValues.PrimarySortDescending));
            Assert.That(Settings.SavedKeys, Does.Not.Contain(KeyValues.SecondarySortKey));
            Assert.That(Settings.SavedKeys, Does.Not.Contain(KeyValues.SecondarySortDescending));
        });
    }

    [Test]
    public async Task RapidNavigatedFromThenTo_CancelsPendingUnsubscribe_AndKeepsSingleSubscription()
    {
        int baselineSubscribers = Settings.OnSettingChangedSubscriberCount;
        _viewModel.OnNavigatedTo(null!);
        Assert.That(Settings.OnSettingChangedSubscriberCount, Is.EqualTo(baselineSubscribers + 1));

        _viewModel.OnNavigatedFrom();
        _viewModel.OnNavigatedTo(null!);

        await Task.Delay(300);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.EventsSubscribed, Is.True);
            Assert.That(Settings.OnSettingChangedSubscriberCount, Is.EqualTo(baselineSubscribers + 1));
        });
        _filterService.Verify(service => service.ClearFilters(), Times.Never);

        _viewModel.OnNavigatedFrom();
        await Task.Delay(300);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.EventsSubscribed, Is.False);
            Assert.That(Settings.OnSettingChangedSubscriberCount, Is.EqualTo(baselineSubscribers));
        });
    }

    [Test]
    public void OnNavigatedTo_NonCustomSort_DoesNotReadCustomSortOrder()
    {
        Settings.ClearTracking();

        _viewModel.OnNavigatedTo(null!);

        Assert.Multiple(() =>
        {
            Assert.That(Settings.ReadKeys, Does.Not.Contain(KeyValues.CustomSortOrder));
            Assert.That(Settings.ReadKeys, Does.Contain(KeyValues.PrimarySortKey));
        });
    }

    [Test]
    public async Task OnNavigatedTo_CustomSort_ReadsAndAppliesSavedOrder()
    {
        Galgame first = new("First");
        Galgame second = new("Second");
        await Settings.SaveSettingAsync(KeyValues.PrimarySortKey, (int)SortKeys.Custom);
        await Settings.SaveSettingAsync(KeyValues.CustomSortOrder,
            new List<string> { second.Uuid.ToString(), first.Uuid.ToString() }, true);
        Settings.ClearTracking();

        _viewModel.OnNavigatedTo(null!);

        Assert.Multiple(() =>
        {
            Assert.That(Settings.ReadKeys, Does.Contain(KeyValues.CustomSortOrder));
            Assert.That(_viewModel.PrimaryKey, Is.EqualTo(SortKeys.Custom));
        });

        // 无 UI 环境下不能给已实现化的 ACV 直接换成非空数据源，先复用同一 Source 再填充并重新应用顺序。
        _galgameService.Galgames.Add(first);
        _galgameService.Galgames.Add(second);
        _viewModel.OnNavigatedTo(null!);

        Assert.Multiple(() =>
        {
            Assert.That(_galgameService.Galgames, Is.EqualTo(new[] { second, first }));
            Assert.That(_viewModel.Source.Cast<Galgame>(), Is.EqualTo(new[] { second, first }));
        });
    }
}
