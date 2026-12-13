using GalgameManager.Contracts.Services;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class CategoryViewModelTest
{
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IFilterService> _filterService = null!;
    private Mock<ICategoryService> _categoryService = null!;
    private Mock<IStaffService> _staffService = null!;
    private CategoryViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _navigationService = new Mock<INavigationService>();
        _filterService = new Mock<IFilterService>();
        _categoryService = new Mock<ICategoryService>();
        _staffService = new Mock<IStaffService>();
        _viewModel = new CategoryViewModel(
            _categoryService.Object,
            _navigationService.Object,
            Mock.Of<ILocalSettingsService>(),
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
}
