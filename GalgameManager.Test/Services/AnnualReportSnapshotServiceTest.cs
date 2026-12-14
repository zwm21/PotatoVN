using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Services;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class AnnualReportSnapshotServiceTest
{
    [Test]
    public void Capture_NormalizesRecordsAndReportsQualityIssues()
    {
        Galgame game = new()
        {
            Name = "Game",
            Developer = "Dev, Second、Third",
            Engine = "Engine",
            Tags = new ObservableCollection<string>(["Tag", "tag"])
        };
        game.PlayedTime["2026/5/1"] = 5;
        game.PlayedTime["2026-05-01"] = 10;
        game.PlayedTime["not-a-date"] = 30;
        game.PlayedTime["2026/5/2"] = 0;
        game.PlayedTime["2026/5/3"] = -5;

        ObservableCollection<Galgame> games = [game];
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(service => service.Galgames).Returns(games);
        Mock<ICategoryService> categoryService = new();
        categoryService.SetupGet(service => service.DeveloperGroup).Returns(new CategoryGroup());
        categoryService.Setup(service => service.GetEngineCategory(It.IsAny<Galgame>())).Returns((Category?)null);
        AnnualReportSnapshotService service = new(gameService.Object, categoryService.Object, TimeProvider.System);

        AnnualReportSnapshot snapshot = service.Capture();

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Games.Single().PlayDays, Has.Count.EqualTo(1));
            Assert.That(snapshot.Games.Single().PlayDays[0].Date, Is.EqualTo(new DateOnly(2026, 5, 1)));
            Assert.That(snapshot.Games.Single().PlayDays[0].Minutes, Is.EqualTo(15));
            Assert.That(snapshot.Games.Single().Tags, Is.EqualTo(new[] { "Tag" }));
            Assert.That(snapshot.Games.Single().Developers, Is.EquivalentTo(new[] { "Dev", "Second", "Third" }));
            Assert.That(snapshot.Quality.InvalidDateRecords, Is.EqualTo(1));
            Assert.That(snapshot.Quality.NonPositiveRecords, Is.EqualTo(2));
            Assert.That(snapshot.Quality.MergedDateRecords, Is.EqualTo(1));
            Assert.That(snapshot.Quality.UnknownAddedDateGames, Is.EqualTo(1));
            Assert.That(snapshot.Quality.GamesWithoutSources, Is.EqualTo(1));
        });
    }

    [Test]
    public void Capture_CanonicalizesAliasesAndPreservesCommaInCompanyName()
    {
        Galgame game = new()
        {
            Name = "Game",
            Developer = "Whirlpool、Akabei Soft2 Co., Ltd."
        };
        ObservableCollection<Galgame> games = [game];
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(service => service.Galgames).Returns(games);
        Mock<ICategoryService> categoryService = new();
        categoryService.SetupGet(service => service.DeveloperGroup).Returns(new CategoryGroup());
        AnnualReportSnapshotService service = new(gameService.Object, categoryService.Object, TimeProvider.System);

        AnnualReportSnapshot snapshot = service.Capture();

        Assert.That(snapshot.Games.Single().Developers,
            Is.EquivalentTo(new[] { "ワールプール", "有限会社AKABEiSOFT2" }));
    }

    [Test]
    public void Capture_DoesNotDuplicateCanonicalCategoryAndRawAlias()
    {
        Galgame game = new() { Name = "Game", Developer = "Whirlpool" };
        Category category = new("ワールプール");
        category.Add(game);
        CategoryGroup developerGroup = new("制作公司", CategoryGroupType.Developer);
        developerGroup.Categories.Add(category);
        ObservableCollection<Galgame> games = [game];
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(service => service.Galgames).Returns(games);
        Mock<ICategoryService> categoryService = new();
        categoryService.SetupGet(service => service.DeveloperGroup).Returns(developerGroup);
        AnnualReportSnapshotService service = new(gameService.Object, categoryService.Object, TimeProvider.System);

        AnnualReportSnapshot snapshot = service.Capture();

        Assert.That(snapshot.Games.Single().Developers, Is.EqualTo(new[] { "ワールプール" }));
    }

    [Test]
    public void Capture_IgnoresStaleCategoryWhenDeveloperFieldIsPresent()
    {
        Galgame game = new() { Name = "Game", Developer = "Daidai Inc." };
        Category stale = new("コットンソフト");
        stale.Add(game);
        CategoryGroup developerGroup = new("制作公司", CategoryGroupType.Developer);
        developerGroup.Categories.Add(stale);
        ObservableCollection<Galgame> games = [game];
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(service => service.Galgames).Returns(games);
        Mock<ICategoryService> categoryService = new();
        categoryService.SetupGet(service => service.DeveloperGroup).Returns(developerGroup);
        AnnualReportSnapshotService service = new(gameService.Object, categoryService.Object, TimeProvider.System);

        AnnualReportSnapshot snapshot = service.Capture();

        Assert.That(snapshot.Games.Single().Developers, Is.EqualTo(new[] { "Daidai Inc." }));
    }
}
