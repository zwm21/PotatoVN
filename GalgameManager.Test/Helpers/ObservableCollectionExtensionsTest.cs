using System.Collections.ObjectModel;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ObservableCollectionExtensionsTest
{
    [Test]
    public void SyncCollection_EmptyTarget_DeduplicatesAndPreservesOrder()
    {
        ObservableCollection<string> target = [];
        List<string> source = ["a", "b", "a", "c", "b"];

        target.SyncCollection(source);

        Assert.That(target, Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [Test]
    public void SyncCollection_NonEmptyTarget_RemovesMissingAndAppendsUniqueNewItems()
    {
        ObservableCollection<string> target = ["a", "b", "c", "b"];
        List<string> source = ["c", "d", "a", "d", "e"];

        target.SyncCollection(source);

        // "b" appears twice in target; matching original HashSet removal semantics, one occurrence is removed.
        Assert.That(target, Is.EqualTo(new[] { "a", "c", "b", "d", "e" }));
    }

    [Test]
    public void SyncCollection_WithSort_MatchesSourceOrder()
    {
        ObservableCollection<string> target = ["c", "a", "b"];
        List<string> source = ["b", "d", "c", "a"];

        target.SyncCollection(source, sort: true);

        Assert.That(target, Is.EqualTo(new[] { "b", "d", "c", "a" }));
    }

    [Test]
    public void SyncCollection_EmptySource_ClearsTarget()
    {
        ObservableCollection<string> target = ["a", "b", "c"];

        target.SyncCollection([]);

        Assert.That(target, Is.Empty);
    }
}
