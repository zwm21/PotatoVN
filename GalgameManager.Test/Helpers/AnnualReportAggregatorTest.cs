using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Sources;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class AnnualReportAggregatorTest
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly ReportDataQuality EmptyQuality = new(0, 0, 0, 0, 0, 0, 0, 0);

    [Test]
    public void Build_EmptySnapshot_ReturnsEmptyResult()
    {
        AnnualReportResult result = AnnualReportAggregator.Build(NewSnapshot(), 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Overview.HasData, Is.False);
            Assert.That(result.Overview.TotalMinutes, Is.Zero);
            Assert.That(result.Works.ShowRanking, Is.False);
            Assert.That(result.Works.TopThreeSharePercent, Is.Null);
            Assert.That(result.Taste.HasData, Is.False);
            Assert.That(result.Evaluation.AverageRating, Is.Null);
            Assert.That(result.Evaluation.RatingCoveragePercent, Is.Zero);
        });
    }

    [Test]
    public void ResolveYear_PrefersCurrentYear_ThenLatestYear_ThenCurrentYear()
    {
        AnnualReportSnapshot withCurrent = NewSnapshot(
            NewGame(Guid.NewGuid(), "Current", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)),
            NewGame(Guid.NewGuid(), "Old", new ReportPlayDaySnapshot(new DateOnly(2025, 1, 1), 60)));
        AnnualReportSnapshot withoutCurrent = NewSnapshot(
            NewGame(Guid.NewGuid(), "Latest", new ReportPlayDaySnapshot(new DateOnly(2025, 1, 1), 60)),
            NewGame(Guid.NewGuid(), "Older", new ReportPlayDaySnapshot(new DateOnly(2024, 1, 1), 60)));

        Assert.Multiple(() =>
        {
            Assert.That(AnnualReportAggregator.ResolveYear(withCurrent), Is.EqualTo(2026));
            Assert.That(AnnualReportAggregator.ResolveYear(withoutCurrent), Is.EqualTo(2025));
            Assert.That(AnnualReportAggregator.ResolveYear(NewSnapshot()), Is.EqualTo(2026));
        });
    }

    [Test]
    public void Build_FiltersByYear_AndUsesOnlyPlayDays()
    {
        Guid gameId = Guid.NewGuid();
        AnnualReportSnapshot snapshot = NewSnapshot(NewGame(
            gameId,
            "Game",
            new ReportPlayDaySnapshot(new DateOnly(2025, 12, 31), 30),
            new ReportPlayDaySnapshot(new DateOnly(2026, 1, 2), 45),
            new ReportPlayDaySnapshot(new DateOnly(2026, 3, 4), 15)));

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Overview.TotalMinutes, Is.EqualTo(60));
            Assert.That(result.Overview.PlayedGameCount, Is.EqualTo(1));
            Assert.That(result.Works.Games.Single().FirstPlayDate, Is.EqualTo(new DateOnly(2026, 1, 2)));
            Assert.That(result.Works.Games.Single().LastPlayDate, Is.EqualTo(new DateOnly(2026, 3, 4)));
        });
    }

    [Test]
    public void Build_MergesSameDayRecords_AndAccumulatesBeyondInt32()
    {
        DateOnly day = new(2026, 5, 1);
        AnnualReportSnapshot snapshot = NewSnapshot(NewGame(
            Guid.NewGuid(),
            "Long game",
            new ReportPlayDaySnapshot(day, 1_500_000_000),
            new ReportPlayDaySnapshot(day, 1_500_000_000)));

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Overview.TotalMinutes, Is.EqualTo(3_000_000_000L));
            Assert.That(result.Works.Games.Single().Minutes, Is.EqualTo(3_000_000_000L));
            Assert.That(result.Works.Games.Single().ActiveDayCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void Build_DoesNotMultiplyMinutesBySourceEntries()
    {
        Guid gameId = Guid.NewGuid();
        ReportGameSnapshot game = NewGame(
                gameId,
                "Multi-source",
                new ReportPlayDaySnapshot(new DateOnly(2026, 2, 1), 60)) with
        {
            Sources =
            [
                new ReportSourceSnapshot(Guid.NewGuid(), Guid.NewGuid(), "A", GalgameSourceType.LocalFolder, "a", true, false),
                new ReportSourceSnapshot(Guid.NewGuid(), Guid.NewGuid(), "B", GalgameSourceType.Virtual, "b", false, true)
            ]
        };

        AnnualReportResult result = AnnualReportAggregator.Build(NewSnapshot(game), 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Overview.TotalMinutes, Is.EqualTo(60));
            Assert.That(result.Collection.MultiSourceGameCount, Is.EqualTo(1));
            Assert.That(result.Collection.SourceTypes.Sum(stat => stat.EntryCount), Is.EqualTo(2));
        });
    }

    [Test]
    public void Build_SmallSampleSuppressesRankingAndAverage()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(
            NewGame(Guid.NewGuid(), "A", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)) with { Rating = 8 },
            NewGame(Guid.NewGuid(), "B", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 2), 120)) with { Rating = 9 });

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Works.ShowRanking, Is.False);
            Assert.That(result.Works.TopThreeSharePercent, Is.Null);
            Assert.That(result.Overview.ShowTopGame, Is.False);
            Assert.That(result.Evaluation.ShowAverage, Is.False);
            Assert.That(result.Evaluation.AverageRating, Is.Null);
            Assert.That(result.Evaluation.RatedGameCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void Build_ThreeGamesShowsRankingAndAverage()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(
            NewGame(Guid.NewGuid(), "A", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)) with { Rating = 8 },
            NewGame(Guid.NewGuid(), "B", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 2), 120)) with { Rating = 9 },
            NewGame(Guid.NewGuid(), "C", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 3), 180)) with { Rating = 10 });

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Works.ShowRanking, Is.True);
            Assert.That(result.Works.TopThreeSharePercent, Is.EqualTo(100));
            Assert.That(result.Evaluation.ShowAverage, Is.True);
            Assert.That(result.Evaluation.AverageRating, Is.EqualTo(9));
        });
    }

    [Test]
    public void Build_AggregatesMonthsAndDistinctQuarterGames()
    {
        Guid gameId = Guid.NewGuid();
        AnnualReportSnapshot snapshot = NewSnapshot(NewGame(
            gameId,
            "Game",
            new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 30),
            new ReportPlayDaySnapshot(new DateOnly(2026, 2, 1), 45),
            new ReportPlayDaySnapshot(new DateOnly(2026, 3, 1), 15)));

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Rhythm.Months[0].Minutes, Is.EqualTo(30));
            Assert.That(result.Rhythm.Months[1].Minutes, Is.EqualTo(45));
            Assert.That(result.Rhythm.Months.Single(month => month.Month == 2).TopGame?.GameId, Is.EqualTo(gameId));
            Assert.That(result.Rhythm.Quarters[0].Minutes, Is.EqualTo(90));
            Assert.That(result.Rhythm.Quarters[0].GameCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void Build_TagsAndProductionCountEachGameOncePerValue()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(NewGame(
            Guid.NewGuid(),
            "Game",
            new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)) with
        {
            Tags = ["A", "a", "B", "PC", "2026-01"],
            Developers = ["Dev", "dev"],
            Engine = "Engine"
        });

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Taste.Tags.Select(tag => tag.Name), Is.EquivalentTo(new[] { "A", "B" }));
            Assert.That(result.Taste.Tags.Single(tag => tag.Name == "A").GameCount, Is.EqualTo(1));
            Assert.That(result.Taste.Tags.Single(tag => tag.Name == "A").Minutes, Is.EqualTo(60));
            Assert.That(result.Taste.TagPairs.Single().GameCount, Is.EqualTo(1));
            Assert.That(result.Production.Developers.Single().GameCount, Is.EqualTo(1));
            Assert.That(result.Production.Developers.Single().Minutes, Is.EqualTo(60));
            Assert.That(result.Production.Engines.Single().GameCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void Build_CollectionSeparatesUnknownAddedDateAndCurrentSources()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(
            NewGame(Guid.NewGuid(), "Unknown date", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)) with { AddedDate = null },
            NewGame(Guid.NewGuid(), "Added", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 2), 60)) with
            {
                AddedDate = new DateOnly(2026, 1, 2),
                Sources = [new ReportSourceSnapshot(Guid.NewGuid(), Guid.NewGuid(), "Local", GalgameSourceType.LocalFolder, "p", true, true)]
            });

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(result.Collection.CurrentLibraryCount, Is.EqualTo(2));
            Assert.That(result.Collection.AddedInYearCount, Is.EqualTo(1));
            Assert.That(result.Collection.UnknownAddedDateCount, Is.EqualTo(1));
            Assert.That(result.Collection.SourceTypes.Single().GameCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void Build_EqualDurationsUseDeterministicNameOrder()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(
            NewGame(Guid.NewGuid(), "Beta", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)),
            NewGame(Guid.NewGuid(), "Alpha", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)));

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.That(result.Works.Games.Select(game => game.Name), Is.EqualTo(new[] { "Alpha", "Beta" }));
    }

    [Test]
    public void Build_CancelledTokenStopsAggregation()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(
            NewGame(Guid.NewGuid(), "Game", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 60)));
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => AnnualReportAggregator.Build(snapshot, 2026, cancellation.Token));
    }

    [Test]
    public void Build_LastYearRange_UsesRolling364DayWindow()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(NewGame(
            Guid.NewGuid(),
            "Game",
            new ReportPlayDaySnapshot(new DateOnly(2025, 6, 15), 10), // today-365，排除
            new ReportPlayDaySnapshot(new DateOnly(2025, 6, 16), 20), // today-364，计入
            new ReportPlayDaySnapshot(new DateOnly(2026, 6, 15), 30)));

        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, AnnualReportRange.LastYear);

        Assert.Multiple(() =>
        {
            Assert.That(result.Range, Is.EqualTo(AnnualReportRange.LastYear));
            Assert.That(result.Year, Is.EqualTo(2026));
            Assert.That(result.Overview.TotalMinutes, Is.EqualTo(50));
            Assert.That(result.Overview.ActiveDayCount, Is.EqualTo(2));
            Assert.That(result.Works.Games.Single().FirstPlayDate, Is.EqualTo(new DateOnly(2025, 6, 16)));
            Assert.That(result.Works.Games.Single().LastPlayDate, Is.EqualTo(new DateOnly(2026, 6, 15)));
        });
    }

    [Test]
    public void Build_AllRange_AccumulatesAcrossYears_AndCountsActiveMonthsByYearMonth()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(NewGame(
            Guid.NewGuid(),
            "Game",
            new ReportPlayDaySnapshot(new DateOnly(2024, 12, 31), 30),
            new ReportPlayDaySnapshot(new DateOnly(2025, 1, 10), 10),
            new ReportPlayDaySnapshot(new DateOnly(2026, 1, 10), 20)));

        AnnualReportResult all = AnnualReportAggregator.Build(snapshot, AnnualReportRange.All);
        AnnualReportResult year = AnnualReportAggregator.Build(snapshot, 2026);

        Assert.Multiple(() =>
        {
            Assert.That(all.Range, Is.EqualTo(AnnualReportRange.All));
            Assert.That(all.Year, Is.EqualTo(2026));
            Assert.That(all.Overview.TotalMinutes, Is.EqualTo(60));
            Assert.That(all.Overview.ActiveMonthCount, Is.EqualTo(3));
            Assert.That(year.Range, Is.EqualTo(AnnualReportRange.ForYear(2026)));
            Assert.That(year.Year, Is.EqualTo(2026));
            Assert.That(year.Overview.TotalMinutes, Is.EqualTo(20));
            Assert.That(year.Overview.ActiveMonthCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void Build_AddedCountSemantics_PerRange()
    {
        AnnualReportSnapshot snapshot = NewSnapshot(
            NewGame(Guid.NewGuid(), "Old", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 10)) with
            {
                AddedDate = new DateOnly(2024, 12, 31)
            },
            NewGame(Guid.NewGuid(), "Boundary", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 10)) with
            {
                AddedDate = new DateOnly(2025, 6, 16)
            },
            NewGame(Guid.NewGuid(), "Recent", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 10)) with
            {
                AddedDate = new DateOnly(2026, 1, 1)
            },
            NewGame(Guid.NewGuid(), "Unknown", new ReportPlayDaySnapshot(new DateOnly(2026, 1, 1), 10)) with
            {
                AddedDate = null
            });

        AnnualReportResult year = AnnualReportAggregator.Build(snapshot, 2026);
        AnnualReportResult lastYear = AnnualReportAggregator.Build(snapshot, AnnualReportRange.LastYear);
        AnnualReportResult all = AnnualReportAggregator.Build(snapshot, AnnualReportRange.All);

        Assert.Multiple(() =>
        {
            Assert.That(year.Collection.AddedInYearCount, Is.EqualTo(1));
            Assert.That(lastYear.Collection.AddedInYearCount, Is.EqualTo(2));
            Assert.That(all.Collection.AddedInYearCount, Is.EqualTo(3));
            Assert.That(all.Collection.UnknownAddedDateCount, Is.EqualTo(1));
        });
    }

    private static AnnualReportSnapshot NewSnapshot(params ReportGameSnapshot[] games)
    {
        return new AnnualReportSnapshot(DateTime.Now, Today, games, EmptyQuality);
    }

    private static ReportGameSnapshot NewGame(Guid id, string name, params ReportPlayDaySnapshot[] days)
    {
        return new ReportGameSnapshot(
            id,
            name,
            null,
            new DateOnly(2020, 1, 1),
            PlayType.Playing,
            0,
            [],
            [],
            null,
            [],
            days);
    }
}
