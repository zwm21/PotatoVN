using System.Collections.ObjectModel;
using CommunityToolkit.WinUI.Collections;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class HomeFilterPanelBuilderTest
{
    [Test]
    public void BuildTagCounts_PreservesDuplicateAndWhitespaceSemantics()
    {
        Galgame first = new("first") { Tags = new ObservableCollection<string> { "a", "a", " ", "b" } };
        Galgame second = new("second") { Tags = new ObservableCollection<string> { "a", "c" } };

        Dictionary<string, int> counts = HomeFilterPanelBuilder.BuildTagCounts([first, second]);

        Assert.That(counts, Is.EquivalentTo(new Dictionary<string, int>
        {
            ["a"] = 3,
            ["b"] = 1,
            ["c"] = 1,
        }));
    }

    [Test]
    public void BuildFilterList_UsesActiveMapAndSharedClickCount()
    {
        AdvancedCollectionView view = new();
        view.Source = new ObservableCollection<HomeViewModelFilter>();
        Dictionary<string, int> iter = new()
        {
            ["b"] = 2,
            ["a"] = 10,
            ["c"] = 5,
        };
        TagFilter active = new("a") { Revert = true };
        Dictionary<string, FilterBase> activeFilters = new() { ["a"] = active };
        Dictionary<string, int> clickCount = new() { ["b/Tag"] = 3 };
        Mock<IFilterService> filterService = new();
        Mock<ILocalSettingsService> settings = new();

        HomeFilterPanelBuilder.BuildFilterList(view, iter, value => value, activeFilters,
            value => new TagFilter(value), filterService.Object, settings.Object, clickCount,
            deferRefresh: false);

        HomeViewModelFilter[] items = Enumerable.Range(0, view.Count)
            .Select(index => (HomeViewModelFilter)view[index]).ToArray();
        HomeViewModelFilter activeItem = items.Single(item => item.Title == "a");
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(item => item.Title), Is.EquivalentTo(new[] { "b", "a", "c" }));
            Assert.That(activeItem.Filter, Is.SameAs(active));
            Assert.That(activeItem.IsChecked, Is.Null);
        });

        HomeViewModelFilter bItem = items.Single(item => item.Title == "b");
        double sortPoint = bItem.SortPoint;
        clickCount["b/Tag"] = 100;
        Assert.That(bItem.SortPoint, Is.EqualTo(sortPoint));
    }

    [Test]
    public void HomeViewModelFilter_ClickReadsLatestSettingsInsteadOfRetainedSnapshot()
    {
        Mock<IFilterService> filterService = new();
        Mock<ILocalSettingsService> settings = new();
        Dictionary<string, int> firstSnapshot = new() { ["tag/Tag"] = 4 };
        Dictionary<string, int> secondSnapshot = new() { ["tag/Tag"] = 10 };
        settings.SetupSequence(service => service.ReadSettingAsync<Dictionary<string, int>>(
                KeyValues.GameFilterClickCnt, false, null, false))
            .ReturnsAsync(firstSnapshot)
            .ReturnsAsync(secondSnapshot);
        HomeViewModelFilter filter = new(new TagFilter("tag"), 0, filterService.Object, settings.Object, false);

        filter.IsChecked = true;
        filter.IsChecked = false;
        filter.IsChecked = true;

        Assert.Multiple(() =>
        {
            Assert.That(firstSnapshot["tag/Tag"], Is.EqualTo(5));
            Assert.That(secondSnapshot["tag/Tag"], Is.EqualTo(11));
            settings.Verify(service => service.ReadSettingAsync<Dictionary<string, int>>(
                KeyValues.GameFilterClickCnt, false, null, false), Times.Exactly(2));
        });
    }

    [TestCase(GalgameChangeKind.None, false)]
    [TestCase(GalgameChangeKind.Images, false)]
    [TestCase(GalgameChangeKind.SourceEntries, false)]
    [TestCase(GalgameChangeKind.Characters, false)]
    [TestCase(GalgameChangeKind.PlayStatus, false)]
    [TestCase(GalgameChangeKind.Metadata, true)]
    [TestCase(GalgameChangeKind.Added, true)]
    [TestCase(GalgameChangeKind.Metadata | GalgameChangeKind.Images, true)]
    public void ShouldInvalidateTagFilters_OnlyForAddedOrMetadata(GalgameChangeKind changes, bool expected)
    {
        Assert.That(HomeViewModel.ShouldInvalidateTagFilters(changes), Is.EqualTo(expected));
    }
}
