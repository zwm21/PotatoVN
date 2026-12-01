using System.Collections.ObjectModel;
using CommunityToolkit.WinUI.Collections;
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
}

