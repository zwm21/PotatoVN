using GalgameManager.Helpers;
using Serilog.Events;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ConsoleLogCompactorTest
{
    private static ConsoleLogEntry Entry(long sequence, LogEventLevel level, string message,
        string? exception = null, ConsoleEntryKind kind = ConsoleEntryKind.Log) =>
        new(sequence, DateTime.Now.AddSeconds(sequence), level, kind, message, exception);

    [Test]
    public void Compact_FoldsAdjacentIdenticalLogsAndKeepsLatestTimestamp()
    {
        ConsoleLogEntry first = Entry(1, LogEventLevel.Information, "same");
        ConsoleLogEntry second = Entry(2, LogEventLevel.Information, "same");
        ConsoleLogEntry third = Entry(3, LogEventLevel.Information, "same");
        ConsoleLogEntry other = Entry(4, LogEventLevel.Information, "other");

        List<ConsoleLogGroup> groups = ConsoleLogCompactor.Compact([first, second, third, other]);

        Assert.Multiple(() =>
        {
            Assert.That(groups, Has.Count.EqualTo(2));
            Assert.That(groups[0].Count, Is.EqualTo(3));
            Assert.That(groups[0].Entry.Sequence, Is.EqualTo(third.Sequence));
            Assert.That(groups[1].Count, Is.EqualTo(1));
            Assert.That(groups[1].Entry.Sequence, Is.EqualTo(other.Sequence));
        });
    }

    [Test]
    public void Compact_DoesNotFoldCommandsOrDifferentLevelMessageException()
    {
        ConsoleLogEntry command1 = Entry(1, LogEventLevel.Information, "> help", null, ConsoleEntryKind.CommandInput);
        ConsoleLogEntry command2 = Entry(2, LogEventLevel.Information, "> help", null, ConsoleEntryKind.CommandInput);
        ConsoleLogEntry log1 = Entry(3, LogEventLevel.Information, "same");
        ConsoleLogEntry differentLevel = Entry(4, LogEventLevel.Warning, "same");
        ConsoleLogEntry differentException = Entry(5, LogEventLevel.Information, "same", "ex");

        List<ConsoleLogGroup> groups =
            ConsoleLogCompactor.Compact([command1, command2, log1, differentLevel, differentException]);

        Assert.That(groups.Select(g => g.Count), Is.EqualTo(new[] { 1, 1, 1, 1, 1 }));
    }

    [Test]
    public void Stats_CountLevelsAndIgnoreCommands()
    {
        ConsoleLogEntry[] entries =
        [
            Entry(1, LogEventLevel.Verbose, "v"),
            Entry(2, LogEventLevel.Debug, "d"),
            Entry(3, LogEventLevel.Information, "i"),
            Entry(4, LogEventLevel.Warning, "w"),
            Entry(5, LogEventLevel.Error, "e"),
            Entry(6, LogEventLevel.Fatal, "f"),
            Entry(7, LogEventLevel.Error, "cmd", null, ConsoleEntryKind.CommandError),
        ];

        ConsoleLevelCounts counts = ConsoleLogStats.Count(entries);
        Assert.Multiple(() =>
        {
            Assert.That(counts.Debug, Is.EqualTo(2));
            Assert.That(counts.Info, Is.EqualTo(1));
            Assert.That(counts.Warning, Is.EqualTo(1));
            Assert.That(counts.Error, Is.EqualTo(2));
            Assert.That(counts.Total, Is.EqualTo(6));
        });

        ConsoleLevelCounts incremental = default;
        foreach (ConsoleLogEntry entry in entries) ConsoleLogStats.Add(ref incremental, entry);
        ConsoleLogStats.Subtract(ref incremental, entries[4]);
        Assert.That(incremental, Is.EqualTo(counts with { Error = 1 }));
    }
}
