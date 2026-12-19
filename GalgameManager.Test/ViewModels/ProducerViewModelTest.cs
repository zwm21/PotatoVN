using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.ViewModels;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class ProducerViewModelTest
{
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IFilterService> _filterService = null!;
    private ProducerViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _navigationService = new Mock<INavigationService>();
        _filterService = new Mock<IFilterService>();
        _viewModel = new ProducerViewModel(_navigationService.Object, _filterService.Object);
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
}
