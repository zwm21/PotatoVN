using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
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
}
