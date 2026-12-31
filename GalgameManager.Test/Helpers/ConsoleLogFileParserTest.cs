using System.Text;
using GalgameManager.Helpers;
using Serilog.Events;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleLogFileParser"/> 测试：单行/多行/异常归并、全级别标签、
/// 共享读、尾部容量截断、坏行与空文件容错、历史文件列表排序。
/// 所有文件都写在独立临时目录里，绝不触碰真实日志目录。
/// </summary>
[TestFixture]
public class ConsoleLogFileParserTest
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "potatovn-console-logparser-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    private string WriteFile(string name, params string[] lines)
    {
        string path = Path.Combine(_tempDir, name);
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
        return path;
    }

    [Test]
    public void ParseLines_SingleLineWithOffset_ParsesTimestampLevelAndMessage()
    {
        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
            ["2026-12-31 20:15:30.123 +08:00 [INF] hello world"]);

        Assert.That(entries, Has.Count.EqualTo(1));
        ConsoleLogEntry entry = entries[0];
        Assert.Multiple(() =>
        {
            Assert.That(entry.Sequence, Is.EqualTo(1));
            Assert.That(entry.Timestamp, Is.EqualTo(new DateTime(2026, 12, 31, 20, 15, 30, 123)));
            Assert.That(entry.Level, Is.EqualTo(LogEventLevel.Information));
            Assert.That(entry.Kind, Is.EqualTo(ConsoleEntryKind.Log));
            Assert.That(entry.Message, Is.EqualTo("hello world"));
            Assert.That(entry.Exception, Is.Null);
        });
    }

    [Test]
    public void ParseLines_NoOffsetVariant_IsSupported()
    {
        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
            ["2026-12-31 20:15:30.123 [WRN] no offset"]);

        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(entries[0].Level, Is.EqualTo(LogEventLevel.Warning));
            Assert.That(entries[0].Message, Is.EqualTo("no offset"));
        });
    }

    [TestCase("VRB", LogEventLevel.Verbose)]
    [TestCase("DBG", LogEventLevel.Debug)]
    [TestCase("INF", LogEventLevel.Information)]
    [TestCase("WRN", LogEventLevel.Warning)]
    [TestCase("ERR", LogEventLevel.Error)]
    [TestCase("FTL", LogEventLevel.Fatal)]
    [TestCase("inf", LogEventLevel.Information)]
    public void ParseLines_AllLevelTags_AreMapped(string tag, LogEventLevel expected)
    {
        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
            [$"2026-01-01 00:00:00.000 +00:00 [{tag}] message"]);

        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Level, Is.EqualTo(expected));
    }

    [Test]
    public void ParseLines_MultiLineMessage_IsMergedIntoMessage()
    {
        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
        [
            "2026-01-01 00:00:00.000 +00:00 [INF] first line",
            "second line",
            "third line",
        ]);

        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(entries[0].Message, Is.EqualTo("first line\nsecond line\nthird line"));
            Assert.That(entries[0].Exception, Is.Null);
        });
    }

    [Test]
    public void ParseLines_ExceptionContinuation_IsAttachedToException()
    {
        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
        [
            "2026-01-01 00:00:00.000 +00:00 [ERR] load failed",
            "System.InvalidOperationException: boom",
            "   at Foo.Bar()",
        ]);

        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(entries[0].Message, Is.EqualTo("load failed"));
            Assert.That(entries[0].Exception,
                Is.EqualTo("System.InvalidOperationException: boom\n   at Foo.Bar()"));
        });
    }

    [Test]
    public void ParseLines_MultipleRecords_AssignSequentialSequenceNumbers()
    {
        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
        [
            "2026-01-01 00:00:00.000 +00:00 [INF] one",
            "2026-01-01 00:00:01.000 +00:00 [WRN] two",
            "2026-01-01 00:00:02.000 +00:00 [ERR] three",
        ]);

        Assert.That(entries.Select(e => e.Sequence), Is.EqualTo(new long[] { 1, 2, 3 }));
        Assert.That(entries.Select(e => e.Message), Is.EqualTo(new[] { "one", "two", "three" }));
    }

    [Test]
    public void ParseLines_BadLinesAndEmptyInput_AreTolerated()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleLogFileParser.ParseLines([]), Is.Empty);
            Assert.That(ConsoleLogFileParser.ParseLines(["garbage", "more garbage"]), Is.Empty);
            Assert.That(ConsoleLogFileParser.ParseLines(["2026-99-99 99:99:99.999 +08:00 [INF] bad"]), Is.Empty);
            Assert.DoesNotThrow(() => ConsoleLogFileParser.ParseLines([null!]));
        });

        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ParseLines(
        [
            "garbage before first record",
            "2026-01-01 00:00:00.000 +00:00 [INF] ok",
            "continuation after ok",
        ]);
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Message, Is.EqualTo("ok\ncontinuation after ok"));
    }

    [Test]
    public void ReadFile_SharedRead_WorksWhileWriterKeepsFileOpen()
    {
        string path = Path.Combine(_tempDir, "log20260101.txt");
        const string line = "2026-01-01 00:00:00.000 +00:00 [INF] live write";
        using FileStream writer = new(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        using StreamWriter streamWriter = new(writer, new UTF8Encoding(false), bufferSize: 1024,
            leaveOpen: true);
        streamWriter.WriteLine(line);
        streamWriter.Flush();

        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ReadFile(path);

        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Message, Is.EqualTo("live write"));
    }

    [Test]
    public void ReadFile_TruncatesToTailMaxEntries()
    {
        string path = WriteFile("log20260101.txt",
            "2026-01-01 00:00:00.000 +00:00 [INF] m0",
            "2026-01-01 00:00:01.000 +00:00 [INF] m1",
            "2026-01-01 00:00:02.000 +00:00 [INF] m2",
            "2026-01-01 00:00:03.000 +00:00 [INF] m3",
            "2026-01-01 00:00:04.000 +00:00 [INF] m4");

        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ReadFile(path, maxEntries: 3);

        Assert.That(entries.Select(e => e.Message), Is.EqualTo(new[] { "m2", "m3", "m4" }));
        Assert.That(entries.Select(e => e.Sequence), Is.EqualTo(new long[] { 1, 2, 3 }));
    }

    [Test]
    public void ReadFile_TruncatesToTailMaxBytes()
    {
        string[] lines = Enumerable.Range(0, 20)
            .Select(i => $"2026-01-01 00:00:{i:00}.000 +00:00 [INF] message-{i:00}")
            .ToArray();
        string path = WriteFile("log20260101.txt", lines);

        IReadOnlyList<ConsoleLogEntry> entries = ConsoleLogFileParser.ReadFile(path, maxEntries: 100,
            maxBytes: 300);

        Assert.That(entries, Is.Not.Empty);
        Assert.That(entries.Count, Is.LessThan(lines.Length));
        Assert.Multiple(() =>
        {
            Assert.That(entries[^1].Message, Is.EqualTo("message-19"));
            Assert.That(entries[0].Message, Is.Not.EqualTo("message-00"));
            foreach (ConsoleLogEntry entry in entries)
                Assert.That(entry.Message, Does.StartWith("message-"));
        });
    }

    [Test]
    public void ReadFile_MissingOrEmptyFile_ReturnsEmpty()
    {
        string empty = Path.Combine(_tempDir, "empty.txt");
        File.WriteAllText(empty, string.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(ConsoleLogFileParser.ReadFile(Path.Combine(_tempDir, "missing.txt")), Is.Empty);
            Assert.That(ConsoleLogFileParser.ReadFile(empty), Is.Empty);
            Assert.That(ConsoleLogFileParser.ReadFile(string.Empty), Is.Empty);
        });
    }

    [Test]
    public void ListLogFiles_ReturnsOnlyLogTxtSortedDescending()
    {
        WriteFile("log20260101.txt", "2026-01-01 00:00:00.000 +00:00 [INF] old");
        WriteFile("log20260102.txt", "2026-01-02 00:00:00.000 +00:00 [INF] new");
        WriteFile("other.txt", "ignored");
        Directory.CreateDirectory(Path.Combine(_tempDir, "nested"));
        WriteFile(Path.Combine("nested", "log20260103.txt"), "ignored nested");

        IReadOnlyList<ConsoleLogFileInfo> files = ConsoleLogFileParser.ListLogFiles(_tempDir);

        Assert.That(files.Select(f => f.Name), Is.EqualTo(new[] { "log20260102.txt", "log20260101.txt" }));
        Assert.That(files.All(f => f.SizeBytes > 0), Is.True);
        Assert.That(ConsoleLogFileParser.ListLogFiles(Path.Combine(_tempDir, "missing")), Is.Empty);
    }
}
