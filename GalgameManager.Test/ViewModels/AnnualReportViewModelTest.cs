using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class AnnualReportViewModelTest
{
    private Mock<IGalgameCollectionService> _gameService = null!;
    private Mock<ICategoryService> _categoryService = null!;
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IInfoService> _infoService = null!;
    private AnnualReportViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _gameService = new Mock<IGalgameCollectionService>();
        _gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        _categoryService = new Mock<ICategoryService>();
        _categoryService.SetupGet(x => x.DeveloperGroup).Returns(new CategoryGroup());
        _navigationService = new Mock<INavigationService>();
        _infoService = new Mock<IInfoService>();

        AnnualReportSnapshotService snapshotService = new(
            _gameService.Object,
            _categoryService.Object,
            TimeProvider.System);
        _viewModel = new AnnualReportViewModel(
            snapshotService,
            _gameService.Object,
            _navigationService.Object,
            _infoService.Object);
    }

    [Test]
    public void SelectTab_AndDrillDown_SupportsStepByStepTryGoBack()
    {
        _viewModel.OnNavigatedTo(null!, NavigationMode.New);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo(0));
            Assert.That(_viewModel.CanGoBack, Is.False);
        });

        _viewModel.SelectTab((int)AnnualReportPage.Taste);
        AnnualReportSelection tagSelection = new() { Tag = "悬疑" };
        _viewModel.NavigateTo(AnnualReportPage.Works, tagSelection);
        _viewModel.NavigateTo(AnnualReportPage.Works, new AnnualReportSelection());

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo((int)AnnualReportPage.Works));
            Assert.That(_viewModel.Selection, Is.EqualTo(new AnnualReportSelection()));
            Assert.That(_viewModel.CanGoBack, Is.True);
        });

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo((int)AnnualReportPage.Works));
            Assert.That(_viewModel.Selection, Is.EqualTo(tagSelection));
            Assert.That(_viewModel.CanGoBack, Is.True);
        });

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo((int)AnnualReportPage.Taste));
            Assert.That(_viewModel.CanGoBack, Is.True);
        });

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo(0));
            Assert.That(_viewModel.CanGoBack, Is.False);
        });

        Assert.That(_viewModel.TryGoBack(), Is.False);
    }

    [Test]
    public void OnNavigatedTo_PreservesCurrentTabAcrossBackAndNewWhileNewClearsBackStack()
    {
        _viewModel.OnNavigatedTo(null!, NavigationMode.New);
        _viewModel.SelectTab((int)AnnualReportPage.Rhythm);
        AnnualReportSelection monthSelection = new() { Month = 8 };
        _viewModel.NavigateTo(AnnualReportPage.Works, monthSelection);
        _viewModel.OnNavigatedFrom();

        _viewModel.OnNavigatedTo(null!, NavigationMode.Back);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo((int)AnnualReportPage.Works));
            Assert.That(_viewModel.Selection, Is.EqualTo(monthSelection));
            Assert.That(_viewModel.CanGoBack, Is.True);
        });

        _viewModel.OnNavigatedFrom();
        _viewModel.OnNavigatedTo(null!, NavigationMode.New);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo((int)AnnualReportPage.Works));
            Assert.That(_viewModel.Selection, Is.EqualTo(monthSelection));
            Assert.That(_viewModel.CanGoBack, Is.False);
        });
    }

    [Test]
    public void NavigateTo_SamePageAndSelection_DoesNotPushDuplicateHistory()
    {
        _viewModel.OnNavigatedTo(null!, NavigationMode.New);
        AnnualReportSelection selection = new() { Developer = "Key" };

        _viewModel.NavigateTo(AnnualReportPage.Works, selection);
        _viewModel.NavigateTo(AnnualReportPage.Works, new AnnualReportSelection { Developer = "Key" });

        Assert.That(_viewModel.TryGoBack(), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo(0));
            Assert.That(_viewModel.CanGoBack, Is.False);
        });
    }

    [Test]
    public async Task Retry_AfterInitializationFailureBeforeNavigation_RestoresHeatmapPage()
    {
        PropertyChangedEventHandler failWhenYearsAreAssigned = (_, e) =>
        {
            if (e.PropertyName == nameof(AnnualReportViewModel.AvailableRanges))
                throw new InvalidOperationException("Simulated initialization failure.");
        };
        _viewModel.PropertyChanged += failWhenYearsAreAssigned;

        _viewModel.OnNavigatedTo(null!, NavigationMode.New);
        _viewModel.PropertyChanged -= failWhenYearsAreAssigned;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsError, Is.True);
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo(-1));
        });

        await _viewModel.RetryCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo(0));
            Assert.That(_viewModel.YearSelectorVisibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(_viewModel.IsError, Is.False);
        });
    }

    [Test]
    public void Initialize_BuildsRangeOptions_AndPreservesInstanceWhenUnchanged()
    {
        _viewModel.OnNavigatedTo(null!, NavigationMode.New);
        ObservableCollection<AnnualReportRangeOption> availableRanges = _viewModel.AvailableRanges;

        Assert.Multiple(() =>
        {
            Assert.That(availableRanges[0].Range, Is.EqualTo(AnnualReportRange.LastYear));
            Assert.That(availableRanges[1].Range, Is.EqualTo(AnnualReportRange.All));
            Assert.That(availableRanges.Skip(2).Select(option => option.Range.Year),
                Does.Contain(DateTime.Today.Year));
            Assert.That(_viewModel.SelectedRange?.Range,
                Is.EqualTo(AnnualReportRange.ForYear(DateTime.Today.Year)));
        });

        _viewModel.OnNavigatedTo(null!, NavigationMode.New);

        Assert.That(_viewModel.AvailableRanges, Is.SameAs(availableRanges));
    }

    [Test]
    public async Task ChangeRange_LoadsNewRange_AndKeepsCurrentTab()
    {
        _viewModel.OnNavigatedTo(null!, NavigationMode.New);
        _viewModel.SelectTab((int)AnnualReportPage.Rhythm);
        AnnualReportRangeOption allOption = _viewModel.AvailableRanges
            .Single(option => Equals(option.Range, AnnualReportRange.All));

        _viewModel.SelectedRange = allOption;
        await WaitUntilAsync(() => !_viewModel.IsStatsLoading);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.SelectedRange, Is.SameAs(allOption));
            Assert.That(_viewModel.SelectedTabIndex, Is.EqualTo((int)AnnualReportPage.Rhythm));
            Assert.That(_viewModel.IsError, Is.False);
        });
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (!condition() && stopwatch.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(10);
        Assert.That(condition(), Is.True);
    }
}
