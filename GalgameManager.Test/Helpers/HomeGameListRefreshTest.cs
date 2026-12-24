using System.Collections.ObjectModel;
using CommunityToolkit.WinUI.Collections;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Windows.Foundation.Collections;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class HomeGameListRefreshTest
{
    private static Galgame CreateGame(string name, DateTime? lastFetchInfoTime = null)
    {
        Galgame game = new(name);
        if (lastFetchInfoTime.HasValue)
            game.LastFetchInfoTime = lastFetchInfoTime.Value;
        return game;
    }

    private static (ObservableCollection<Galgame> Source, AdvancedCollectionView View) CreateView(
        bool liveShaping, params Galgame[] games)
    {
        ObservableCollection<Galgame> source = [];
        AdvancedCollectionView view = new(source, liveShaping);
        foreach (Galgame game in games)
            source.Add(game);
        return (source, view);
    }

    private static List<Galgame> ViewGames(AdvancedCollectionView view) => [.. view.Cast<Galgame>()];

    [Test]
    public void RefreshMutatedGame_CustomSort_KeepsOrderAndEmitsNoEventsWhenFilterUnchanged()
    {
        Galgame a = CreateGame("A");
        Galgame b = CreateGame("B");
        Galgame c = CreateGame("C");
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(true, a, b, c);
        view.Filter = _ => true;
        var vectorChangedCount = 0;
        var resetCount = 0;
        view.VectorChanged += (_, args) =>
        {
            vectorChangedCount++;
            if (args.CollectionChange == CollectionChange.Reset)
                resetCount++;
        };

        b.Name.Value = "B updated";
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.Custom);

        Assert.Multiple(() =>
        {
            Assert.That(ViewGames(view), Is.EqualTo(new[] { a, b, c }));
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
            Assert.That(vectorChangedCount, Is.Zero);
            Assert.That(resetCount, Is.Zero);
        });
    }

    [Test]
    public void RefreshMutatedGame_CustomSort_FilteredOutItemLeavesViewWithoutReorderingSource()
    {
        Galgame a = CreateGame("A");
        Galgame b = CreateGame("B");
        Galgame c = CreateGame("C");
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(true, a, b, c);
        view.Filter = game => ((Galgame)game).Name.Value != "hidden";
        var resetCount = 0;
        view.VectorChanged += (_, args) =>
        {
            if (args.CollectionChange == CollectionChange.Reset)
                resetCount++;
        };

        b.Name.Value = "hidden";
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.Custom);

        Assert.Multiple(() =>
        {
            Assert.That(ViewGames(view), Is.EqualTo(new[] { a, c }));
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
            Assert.That(resetCount, Is.Zero);
        });
    }

    [Test]
    public void RefreshMutatedGame_CustomSort_FilteredItemReturnsToOriginalPosition()
    {
        Galgame a = CreateGame("A");
        Galgame b = CreateGame("B");
        Galgame c = CreateGame("C");
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(true, a, b, c);
        view.Filter = game => ((Galgame)game).Name.Value != "hidden";

        b.Name.Value = "hidden";
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.Custom);
        Assert.That(ViewGames(view), Is.EqualTo(new[] { a, c }));

        b.Name.Value = "B";
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.Custom);

        Assert.Multiple(() =>
        {
            Assert.That(ViewGames(view), Is.EqualTo(new[] { a, b, c }));
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
        });
    }

    [Test]
    public void RefreshMutatedGame_NonCustomSort_ResortsAndRefiltersWithoutMutatingSource()
    {
        Galgame a = CreateGame("A", new DateTime(2026, 1, 3));
        Galgame b = CreateGame("B", new DateTime(2026, 1, 1));
        Galgame c = CreateGame("C", new DateTime(2026, 1, 2));
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(false, a, b, c);
        view.Filter = game => ((Galgame)game).Name.Value != "hidden";
        view.SortDescriptions.Add(new SortDescription(nameof(Galgame.LastFetchInfoTime), SortDirection.Ascending));
        Assert.That(ViewGames(view), Is.EqualTo(new[] { b, c, a }));

        b.LastFetchInfoTime = new DateTime(2026, 1, 4);
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.LastFetchInfoTime);

        Assert.Multiple(() =>
        {
            Assert.That(ViewGames(view), Is.EqualTo(new[] { c, a, b }));
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
        });

        b.Name.Value = "hidden";
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.LastFetchInfoTime);

        Assert.Multiple(() =>
        {
            Assert.That(ViewGames(view), Is.EqualTo(new[] { c, a }));
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RefreshFilter_WithSortDescriptions_ReappliesSortOrder(bool liveShaping)
    {
        Galgame a = CreateGame("A", new DateTime(2026, 1, 3));
        Galgame b = CreateGame("B", new DateTime(2026, 1, 1));
        Galgame c = CreateGame("C", new DateTime(2026, 1, 2));
        (_, AdvancedCollectionView view) = CreateView(liveShaping, a, b, c);
        view.Filter = game => ((Galgame)game).Name.Value != "hidden";
        view.SortDescriptions.Add(new SortDescription(nameof(Galgame.LastFetchInfoTime), SortDirection.Ascending));
        Assert.That(ViewGames(view), Is.EqualTo(new[] { b, c, a }));

        b.Name.Value = "hidden";
        view.RefreshFilter();
        Assert.That(ViewGames(view), Is.EqualTo(new[] { c, a }));

        b.Name.Value = "B";
        view.RefreshFilter();
        Assert.That(ViewGames(view), Is.EqualTo(new[] { b, c, a }));
    }

    [TestCase(SortKeys.Custom)]
    [TestCase(SortKeys.LastFetchInfoTime)]
    public void RefreshMutatedGame_AbsentOrStaleGameIsIgnored(SortKeys primaryKey)
    {
        Galgame a = CreateGame("A");
        Galgame b = CreateGame("B");
        Galgame c = CreateGame("C");
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(true, a, b, c);
        Galgame absent = CreateGame("absent");
        Galgame stale = CreateGame("stale");
        stale.Uuid = a.Uuid;
        var vectorChangedCount = 0;
        view.VectorChanged += (_, _) => vectorChangedCount++;

        HomeViewModel.RefreshMutatedGame(view, absent, primaryKey);
        HomeViewModel.RefreshMutatedGame(view, stale, primaryKey);

        Assert.Multiple(() =>
        {
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
            Assert.That(ViewGames(view), Is.EqualTo(new[] { a, b, c }));
            Assert.That(vectorChangedCount, Is.Zero);
        });
    }

    [Test]
    public void ApplySortDescriptions_DefersRefreshAndProducesSortedView()
    {
        Galgame a = CreateGame("A", new DateTime(2026, 1, 3));
        Galgame b = CreateGame("B", new DateTime(2026, 1, 1));
        Galgame c = CreateGame("C", new DateTime(2026, 1, 2));
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(false, a, b, c);
        var vectorChangedCount = 0;
        view.VectorChanged += (_, _) => vectorChangedCount++;

        HomeViewModel.ApplySortDescriptions(view,
            new SortDescription(nameof(Galgame.LastFetchInfoTime), SortDirection.Ascending));

        Assert.Multiple(() =>
        {
            Assert.That(ViewGames(view), Is.EqualTo(new[] { b, c, a }));
            Assert.That(source, Is.EqualTo(new[] { a, b, c }));
            Assert.That(vectorChangedCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void ReorderCollection_Permutation_MatchesTargetAndUsesMoveNotifications()
    {
        Galgame a = CreateGame("A");
        Galgame b = CreateGame("B");
        Galgame c = CreateGame("C");
        Galgame d = CreateGame("D");
        BatchObservableCollection<Galgame> source = [];
        AdvancedCollectionView view = new(source, false);
        source.Add(a);
        source.Add(b);
        source.Add(c);
        source.Add(d);
        List<Galgame> target = [c, a, d, b];
        var moveCount = 0;
        var resetCount = 0;
        source.CollectionChanged += (_, args) =>
        {
            if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move) moveCount++;
            if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) resetCount++;
        };

        HomeViewModel.ReorderCollection(source, target);

        Assert.Multiple(() =>
        {
            Assert.That(source, Is.EqualTo(target));
            Assert.That(ViewGames(view), Is.EqualTo(target));
            Assert.That(moveCount, Is.Zero);
            Assert.That(resetCount, Is.EqualTo(1));
        });
    }

    [TestCase(new[] { 0, 0, 3 })]
    [TestCase(new[] { 4, 1 })]
    [TestCase(new[] { 0, 0, 1, 2 })]
    public void ReorderCollection_DuplicatesAndMissingItems_MatchesOriginalAlgorithm(int[] targetIndexes)
    {
        Galgame a = CreateGame("A");
        Galgame b = CreateGame("B");
        Galgame c = CreateGame("C");
        Galgame missing = CreateGame("missing");
        Galgame[] items = [a, b, a, c];
        List<Galgame> target = targetIndexes.Select(index => index == 4 ? missing : items[index]).ToList();
        ObservableCollection<Galgame> expected = new(items);
        ObservableCollection<Galgame> actual = new(items);
        for (var i = 0; i < target.Count && i < expected.Count; i++)
        {
            int oldIndex = expected.IndexOf(target[i]);
            if (oldIndex != i && oldIndex != -1)
                expected.Move(oldIndex, i);
        }

        HomeViewModel.ReorderCollection(actual, target);

        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void LiveShaping_ObservesLastPlayButNotNestedNameOrRating()
    {
        Galgame a = CreateGame("A", new DateTime(2026, 1, 1));
        Galgame b = CreateGame("B", new DateTime(2026, 1, 2));
        a.Rating = 1;
        b.Rating = 2;
        (ObservableCollection<Galgame> source, AdvancedCollectionView view) = CreateView(true, a, b);
        view.Filter = game => ((Galgame)game).Name.Value != "hidden";
        view.SortDescriptions.Add(new SortDescription(nameof(Galgame.LastFetchInfoTime), SortDirection.Ascending));

        b.LastFetchInfoTime = new DateTime(2025, 12, 31);
        Assert.That(ViewGames(view), Is.EqualTo(new[] { b, a }));

        b.Name.Value = "hidden";
        Assert.That(ViewGames(view), Does.Contain(b));
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.LastFetchInfoTime);
        Assert.That(ViewGames(view), Is.EqualTo(new[] { a }));

        b.Name.Value = "B";
        HomeViewModel.RefreshMutatedGame(view, b, SortKeys.LastFetchInfoTime);
        Assert.That(ViewGames(view), Is.EqualTo(new[] { b, a }));

        (_, AdvancedCollectionView ratingView) = CreateView(true, a, b);
        ratingView.SortDescriptions.Add(new SortDescription(nameof(Galgame.Rating), SortDirection.Ascending));
        b.Rating.Value = 0;
        Assert.That(ViewGames(ratingView), Is.EqualTo(new[] { a, b }));
        HomeViewModel.RefreshMutatedGame(ratingView, b, SortKeys.Rating);
        Assert.That(ViewGames(ratingView), Is.EqualTo(new[] { b, a }));
        Assert.That(source, Is.EqualTo(new[] { a, b }));
    }
}