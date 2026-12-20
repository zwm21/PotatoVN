using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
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

    [SetUp]
    public void SetUp()
    {
        _navigationService = new Mock<INavigationService>();
        _filterService = new Mock<IFilterService>();
        _infoService = new Mock<IInfoService>();
        _viewModel = new ProducerViewModel(_navigationService.Object, _filterService.Object,
            infoService: _infoService.Object);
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
}
