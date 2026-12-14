using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.Views.GalgamePagePanel;
using Moq;

namespace GalgameManager.Test;

[TestFixture]
public class GameHeaderPanelTest
{
    [Test]
    public void CreateDeveloperItems_UsesDeveloperCategoriesInsteadOfRawSeparators()
    {
        Galgame game = new("ナツメグ") { Developer = "コットンソフト、Daidai Inc." };
        Category cottonSoft = new("コットンソフト");
        Category daidai = new("Daidai Inc.");
        Category status = new("在玩");
        cottonSoft.Add(game);
        daidai.Add(game);
        status.Add(game);
        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(x => x.IsInCategoryGroup(cottonSoft, CategoryGroupType.Developer)).Returns(true);
        categoryService.Setup(x => x.IsInCategoryGroup(daidai, CategoryGroupType.Developer)).Returns(true);
        categoryService.Setup(x => x.IsInCategoryGroup(status, CategoryGroupType.Developer)).Returns(false);

        IReadOnlyList<GameHeaderPanelDeveloperItem> items = GameHeaderPanel.CreateDeveloperItems(game, categoryService.Object);

        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items[0].Name, Is.EqualTo("コットンソフト"));
            Assert.That(items[0].Category, Is.SameAs(cottonSoft));
            Assert.That(items[0].IsNavigable, Is.True);
            Assert.That(items[1].Name, Is.EqualTo("Daidai Inc."));
            Assert.That(items[1].Category, Is.SameAs(daidai));
            Assert.That(items[1].IsNavigable, Is.True);
        });
    }

    [Test]
    public void CreateDeveloperItems_UsesCategoryNameWithCommaAsSingleItem()
    {
        Galgame game = new("测试游戏") { Developer = "Akabei Soft2 Co., Ltd." };
        Category category = new("有限会社AKABEiSOFT2");
        category.Add(game);
        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(x => x.IsInCategoryGroup(category, CategoryGroupType.Developer)).Returns(true);

        IReadOnlyList<GameHeaderPanelDeveloperItem> items = GameHeaderPanel.CreateDeveloperItems(game, categoryService.Object);

        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(1));
            Assert.That(items[0].Category, Is.SameAs(category));
            Assert.That(items[0].Name, Is.EqualTo("有限会社AKABEiSOFT2"));
        });
    }

    [Test]
    public void CreateDeveloperItems_NoCategories_FallsBackToReadOnlyNames()
    {
        Galgame game = new("测试游戏") { Developer = "コットンソフト、Daidai Inc." };

        IReadOnlyList<GameHeaderPanelDeveloperItem> items = GameHeaderPanel.CreateDeveloperItems(game, Mock.Of<ICategoryService>());

        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items[0].Name, Is.EqualTo("コットンソフト"));
            Assert.That(items[0].Category, Is.Null);
            Assert.That(items[0].IsNavigable, Is.False);
            Assert.That(items[1].Name, Is.EqualTo("Daidai Inc."));
            Assert.That(items[1].Category, Is.Null);
            Assert.That(items[1].IsNavigable, Is.False);
        });
    }

    [Test]
    public void CreateDeveloperItems_StaleCategory_UsesCurrentDeveloperName()
    {
        Galgame game = new("测试游戏") { Developer = "Daidai Inc." };
        Category stale = new("コットンソフト");
        stale.Add(game);
        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(x => x.IsInCategoryGroup(stale, CategoryGroupType.Developer)).Returns(true);

        IReadOnlyList<GameHeaderPanelDeveloperItem> items = GameHeaderPanel.CreateDeveloperItems(game, categoryService.Object);

        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(1));
            Assert.That(items[0].Name, Is.EqualTo("Daidai Inc."));
            Assert.That(items[0].Category, Is.Null);
            Assert.That(items[0].IsNavigable, Is.False);
        });
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase(Galgame.DefaultString)]
    public void CreateDeveloperItems_EmptyOrDefaultDeveloper_ReturnsNoItems(string developer)
    {
        Galgame game = new("测试游戏") { Developer = developer };
        Category category = new("制作公司");
        category.Add(game);

        IReadOnlyList<GameHeaderPanelDeveloperItem> items = GameHeaderPanel.CreateDeveloperItems(game, Mock.Of<ICategoryService>());

        Assert.That(items, Is.Empty);
    }

    [Test]
    public void NavigateToProducerDetail_SecondDeveloperOpensMatchingProducerDetailBeforeSaving()
    {
        Category first = new("コットンソフト");
        Category second = new("Daidai Inc.");
        GameHeaderPanelDeveloperItem item = new(second, second.Name);
        Mock<INavigationService> navigationService = new();
        Mock<ICategoryService> categoryService = new();
        bool navigated = false;
        navigationService.Setup(x => x.NavigateTo(
                typeof(ProducerViewModel).FullName!,
                It.IsAny<object?>(),
                false, ""))
            .Callback(() => navigated = true);
        categoryService.Setup(x => x.Save(second, null))
            .Callback(() => Assert.That(navigated, Is.True));

        GameHeaderPanel.NavigateToProducerDetail(item, navigationService.Object, categoryService.Object);

        Assert.Multiple(() =>
        {
            Assert.That(second.LastClicked, Is.GreaterThan(DateTime.MinValue));
            categoryService.Verify(x => x.Save(second, null), Times.Once);
            navigationService.Verify(x => x.NavigateTo(
                typeof(ProducerViewModel).FullName!,
                It.Is<Category>(category => ReferenceEquals(category, second)),
                false, ""), Times.Once);
            navigationService.Verify(x => x.NavigateTo(
                typeof(HomeViewModel).FullName!,
                It.IsAny<object?>(),
                It.IsAny<bool>(),
                It.IsAny<string>()), Times.Never);
            Assert.That(first.LastClicked, Is.EqualTo(DateTime.MinValue));
        });
    }

    [Test]
    public void NavigateToProducerDetail_ReadOnlyItemDoesNotNavigate()
    {
        GameHeaderPanelDeveloperItem item = new(null, "Unknown Studio");
        Mock<INavigationService> navigationService = new();
        Mock<ICategoryService> categoryService = new();

        GameHeaderPanel.NavigateToProducerDetail(item, navigationService.Object, categoryService.Object);

        navigationService.Verify(x => x.NavigateTo(
            It.IsAny<string>(), It.IsAny<object?>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
        categoryService.Verify(x => x.Save(It.IsAny<Category>(), It.IsAny<CategoryGroup>()), Times.Never);
    }
}
