using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class NavigationHelperTest
{
    [TestCase(CategoryGroupType.Staff)]
    [TestCase(CategoryGroupType.Seiyu)]
    public void TryNavigateToCategoryDetail_StaffAndSeiyuNavigateToStaffPage(CategoryGroupType groupType)
    {
        Staff staff = new() { JapaneseName = "画师" };
        Category category = new("画师") { Id = staff.Id };
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);
        Mock<INavigationService> navigationService = new();

        bool navigated = NavigationHelper.TryNavigateToCategoryDetail(
            navigationService.Object, category, groupType, null, staffService.Object);

        Assert.Multiple(() =>
        {
            Assert.That(navigated, Is.True);
            navigationService.Verify(x => x.NavigateTo(
                typeof(StaffViewModel).FullName!,
                It.Is<StaffPageNavParameter>(parameter => ReferenceEquals(parameter.Staff, staff)),
                false, ""), Times.Once);
        });
    }

    [Test]
    public void TryNavigateToCategoryDetail_DeveloperNavigatesToProducerPage()
    {
        Category category = new("制作公司");
        Mock<INavigationService> navigationService = new();

        bool navigated = NavigationHelper.TryNavigateToCategoryDetail(
            navigationService.Object, category, CategoryGroupType.Developer, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(navigated, Is.True);
            navigationService.Verify(x => x.NavigateTo(
                typeof(ProducerViewModel).FullName!,
                It.Is<Category>(parameter => ReferenceEquals(parameter, category)),
                false, ""), Times.Once);
        });
    }

    [Test]
    public void TryNavigateToCategoryDetail_InfersDeveloperGroupForMixedStream()
    {
        Category category = new("制作公司");
        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(x => x.IsInCategoryGroup(category, CategoryGroupType.Developer)).Returns(true);
        Mock<INavigationService> navigationService = new();

        bool navigated = NavigationHelper.TryNavigateToCategoryDetail(
            navigationService.Object, category, null, categoryService.Object, null);

        Assert.That(navigated, Is.True);
        navigationService.Verify(x => x.NavigateTo(
            typeof(ProducerViewModel).FullName!,
            It.Is<Category>(parameter => ReferenceEquals(parameter, category)),
            false, ""), Times.Once);
    }

    [Test]
    public void TryNavigateToCategoryDetail_MissingStaffReturnsFalse()
    {
        Category category = new("丢失人物");
        Mock<IStaffService> staffService = new();
        Mock<INavigationService> navigationService = new();

        bool navigated = NavigationHelper.TryNavigateToCategoryDetail(
            navigationService.Object, category, CategoryGroupType.Staff, null, staffService.Object);

        Assert.Multiple(() =>
        {
            Assert.That(navigated, Is.False);
            navigationService.Verify(x => x.NavigateTo(
                It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
        });
    }

    [Test]
    public void TryNavigateToCategoryDetail_OtherGroupReturnsFalse()
    {
        Category category = new("自定义分类");
        Mock<INavigationService> navigationService = new();

        bool navigated = NavigationHelper.TryNavigateToCategoryDetail(
            navigationService.Object, category, CategoryGroupType.Custom, null, null);

        Assert.That(navigated, Is.False);
    }

    [Test]
    public void TryNavigateToCategoryDetail_InfersSeiyuGroupAndNavigatesToStaffPage()
    {
        Staff staff = new() { JapaneseName = "声优" };
        Category category = new("声优") { Id = staff.Id };
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);
        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(x => x.IsInCategoryGroup(category, CategoryGroupType.Seiyu)).Returns(true);
        Mock<INavigationService> navigationService = new();

        bool navigated = NavigationHelper.TryNavigateToCategoryDetail(
            navigationService.Object, category, null, categoryService.Object, staffService.Object);

        Assert.That(navigated, Is.True);
        navigationService.Verify(x => x.NavigateTo(
            typeof(StaffViewModel).FullName!,
            It.Is<StaffPageNavParameter>(parameter => ReferenceEquals(parameter.Staff, staff)),
            false, ""), Times.Once);
    }

    [Test]
    public void CreateCategoryNavigationFilter_SeiyuReturnsStaffFilter()
    {
        Staff staff = new() { JapaneseName = "声优" };
        Category category = new("声优") { Id = staff.Id };
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);

        FilterBase filter = NavigationHelper.CreateCategoryNavigationFilter(
            category, CategoryGroupType.Seiyu, null, staffService.Object);

        Assert.That(filter, Is.TypeOf<StaffFilter>());
        Assert.That(((StaffFilter)filter).Staff, Is.SameAs(staff));
    }

    [Test]
    public void NavigateToGalgamePage_FallsBackToPublicNavigateTo_ForNonConcreteService()
    {
        Galgame game = new("Game");
        GalgamePageParameter parameter = new() { Galgame = game };
        Mock<INavigationService> navigationService = new();
        navigationService.Setup(x => x.NavigateTo(
            typeof(GalgameViewModel).FullName!, parameter, false, "")).Returns(true);

        NavigationHelper.NavigateToGalgamePage(navigationService.Object, parameter);

        Assert.Multiple(() =>
        {
            navigationService.Verify(x => x.SetListDataItemForNextConnectedAnimation(game), Times.Once);
            navigationService.Verify(x => x.NavigateTo(
                typeof(GalgameViewModel).FullName!, parameter, false, ""), Times.Once);
        });
    }
}
