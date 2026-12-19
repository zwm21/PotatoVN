using GalgameManager.Contracts.Services;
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
}
