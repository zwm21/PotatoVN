using System.Collections.Concurrent;
using System.Diagnostics;
using GalgameManager.Helpers;
using Serilog.Events;
using Serilog.Parsing;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="InMemoryLogSink"/> 测试。<br/>
/// 重点盯四件事：满环环绕后的增量同步准确性（这是不用列表下标、改用单调
/// <see cref="ConsoleLogEntry.Sequence"/> 的全部理由）、命令回显与日志共用缓冲、
/// <see cref="InMemoryLogSink.Clear"/> 不复序号位、以及多线程并发 <see cref="InMemoryLogSink.Emit"/>
/// 不丢条目不抛异常。
/// </summary>
[TestFixture]
public class InMemoryLogSinkTest
{
    private static LogEvent Log(LogEventLevel level, string message, Exception? exception = null)
        // Serilog 4.2 的 MessageTemplate 没有解析构造函数，只有 (text, parsedTokens)，
        // 传空 token 列表会让 RenderMessage() 按 token 渲染出空串；Parse 也是实例方法。
        => new(DateTimeOffset.Now, level, exception, new MessageTemplateParser().Parse(message), []);

    // IReadOnlyList<T> 没有 ConvertAll（那是 List<T> 的成员），用普通静态辅助方法补一层。
    // 这些都是普通托管集合，LINQ 完全安全——不是 WinRT 投影集合。
    private static long[] Sequences(IReadOnlyList<ConsoleLogEntry> entries)
        => [.. entries.Select(e => e.Sequence)];

    private static string[] Messages(IReadOnlyList<ConsoleLogEntry> entries)
        => [.. entries.Select(e => e.Message)];

    private static ConsoleEntryKind[] Kinds(IReadOnlyList<ConsoleLogEntry> entries)
        => [.. entries.Select(e => e.Kind)];

    private static ConsoleLogEntry Command(ConsoleEntryKind kind, string message)
    {
        // 经 AppendCommand 写入，避免直接 new 时手写序号
        InMemoryLogSink sink = new(16);
        sink.AppendCommand(kind, message);
        return sink.Snapshot()[0];
    }

    [Test]
    public void DefaultCapacity_IsTwoThousand()
    {
        Assert.That(new InMemoryLogSink().Capacity, Is.EqualTo(2000));
    }

    [Test]
    public void Emit_AssignsMonotonicSequenceStartingFromOne()
    {
        InMemoryLogSink sink = new();

        sink.Emit(Log(LogEventLevel.Information, "first"));
        sink.Emit(Log(LogEventLevel.Warning, "second"));
        sink.Emit(Log(LogEventLevel.Error, "third"));

        Assert.Multiple(() =>
        {
            Assert.That(sink.Count, Is.EqualTo(3));
            Assert.That(sink.LatestSequenceId, Is.EqualTo(3));
            Assert.That(Sequences(sink.Snapshot()), Is.EqualTo(new long[] { 1, 2, 3 }));
        });
    }

    [Test]
    public void Emit_PreRendersMessageAndException()
    {
        Exception boom = new("boom");
        InMemoryLogSink sink = new();

        sink.Emit(Log(LogEventLevel.Error, "something failed", boom));

        ConsoleLogEntry entry = sink.Snapshot()[0];
        Assert.Multiple(() =>
        {
            Assert.That(entry.Kind, Is.EqualTo(ConsoleEntryKind.Log));
            Assert.That(entry.Level, Is.EqualTo(LogEventLevel.Error));
            Assert.That(entry.Message, Is.EqualTo("something failed"));
            Assert.That(entry.Exception, Does.Contain("boom"));
        });
    }

    [Test]
    public void Snapshot_ReturnsChronologicalOrder()
    {
        InMemoryLogSink sink = new();
        for (var i = 1; i <= 5; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        Assert.That(Messages(sink.Snapshot()),
            Is.EqualTo(new[] { "msg1", "msg2", "msg3", "msg4", "msg5" }));
    }

    [Test]
    public void GetEntriesSince_Zero_ReturnsAll()
    {
        InMemoryLogSink sink = new();
        for (var i = 1; i <= 4; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        Assert.That(sink.GetEntriesSince(0).Count, Is.EqualTo(4));
    }

    [Test]
    public void GetEntriesSince_AfterLatest_ReturnsEmpty()
    {
        InMemoryLogSink sink = new();
        sink.Emit(Log(LogEventLevel.Information, "a"));

        Assert.That(sink.GetEntriesSince(sink.LatestSequenceId), Is.Empty);
    }

    [Test]
    public void GetEntriesSince_ReturnsOnlyNewEntries()
    {
        InMemoryLogSink sink = new();
        for (var i = 1; i <= 3; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        IReadOnlyList<ConsoleLogEntry> first = sink.GetEntriesSince(0);
        sink.Emit(Log(LogEventLevel.Information, "msg4"));
        sink.Emit(Log(LogEventLevel.Information, "msg5"));

        IReadOnlyList<ConsoleLogEntry> second = sink.GetEntriesSince(first[^1].Sequence);
        Assert.Multiple(() =>
        {
            Assert.That(first.Count, Is.EqualTo(3));
            Assert.That(second.Count, Is.EqualTo(2));
            Assert.That(Sequences(second), Is.EqualTo(new long[] { 4, 5 }));
            Assert.That(Messages(second), Is.EqualTo(new[] { "msg4", "msg5" }));
        });
    }

    [Test]
    public void Capacity_OverwritesOldestAndKeepsLatest()
    {
        InMemoryLogSink sink = new(3);
        for (var i = 1; i <= 5; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        Assert.Multiple(() =>
        {
            Assert.That(sink.Count, Is.EqualTo(3));
            Assert.That(Messages(sink.Snapshot()),
                Is.EqualTo(new[] { "msg3", "msg4", "msg5" }));
            Assert.That(Sequences(sink.Snapshot()),
                Is.EqualTo(new long[] { 3, 4, 5 }));
            Assert.That(sink.LatestSequenceId, Is.EqualTo(5));
        });
    }

    [Test]
    public void GetEntriesSince_AfterWraparound_StaysIncremental()
    {
        // 满环后下标比对会失效；序号游标不受影响
        InMemoryLogSink sink = new(3);
        for (var i = 1; i <= 5; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        Assert.That(sink.GetEntriesSince(5), Is.Empty, "已消费到最新，不应重复");

        sink.Emit(Log(LogEventLevel.Information, "msg6"));
        IReadOnlyList<ConsoleLogEntry> delta = sink.GetEntriesSince(5);
        Assert.Multiple(() =>
        {
            Assert.That(delta.Count, Is.EqualTo(1));
            Assert.That(delta[0].Sequence, Is.EqualTo(6));
            Assert.That(delta[0].Message, Is.EqualTo("msg6"));
        });
    }

    [Test]
    public void GetEntriesSince_StaleCursor_ReturnsWholeBuffer()
    {
        // 游标早于已被淘汰的最旧序号时，宁多给也不少给
        InMemoryLogSink sink = new(3);
        for (var i = 1; i <= 5; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        IReadOnlyList<ConsoleLogEntry> delta = sink.GetEntriesSince(1);
        Assert.That(Sequences(delta), Is.EqualTo(new long[] { 3, 4, 5 }));
    }

    [Test]
    public void Clear_EmptiesBufferButKeepsSequenceMonotonic()
    {
        // 清屏后继续从当前序号往后走，否则「清屏后正在等增量的 UI」会把旧条目重渲染一遍
        InMemoryLogSink sink = new();
        for (var i = 1; i <= 3; i++) sink.Emit(Log(LogEventLevel.Information, $"msg{i}"));

        sink.Clear();

        Assert.Multiple(() =>
        {
            Assert.That(sink.Count, Is.EqualTo(0));
            Assert.That(sink.LatestSequenceId, Is.EqualTo(3), "序号位不复归");
            Assert.That(sink.Snapshot(), Is.Empty);
        });

        sink.Emit(Log(LogEventLevel.Information, "after-clear"));
        Assert.Multiple(() =>
        {
            Assert.That(sink.Count, Is.EqualTo(1));
            Assert.That(sink.Snapshot()[0].Sequence, Is.EqualTo(4));
            Assert.That(sink.GetEntriesSince(3).Count, Is.EqualTo(1));
        });
    }

    [Test]
    public void AppendCommand_SharesBufferAndSequenceWithLogs()
    {
        InMemoryLogSink sink = new();
        sink.AppendCommand(ConsoleEntryKind.CommandInput, "help");
        sink.Emit(Log(LogEventLevel.Information, "log line"));
        sink.AppendCommand(ConsoleEntryKind.CommandError, "boom");

        IReadOnlyList<ConsoleLogEntry> all = sink.Snapshot();
        Assert.Multiple(() =>
        {
            Assert.That(all.Count, Is.EqualTo(3));
            Assert.That(Sequences(all), Is.EqualTo(new long[] { 1, 2, 3 }));
            Assert.That(Kinds(all), Is.EqualTo(new[]
            {
                ConsoleEntryKind.CommandInput, ConsoleEntryKind.Log, ConsoleEntryKind.CommandError,
            }));
        });
    }

    [Test]
    public void AppendCommand_NullMessage_BecomesEmptyString()
    {
        InMemoryLogSink sink = new();

        Assert.DoesNotThrow(() => sink.AppendCommand(ConsoleEntryKind.CommandOutput, null!));
        Assert.That(sink.Snapshot()[0].Message, Is.EqualTo(string.Empty));
    }

    [Test]
    public void AlternatingEmitAndAppendCommand_KeepsSequenceMonotonic()
    {
        // 控制台页增量同步的安全网依赖这条性质：SyncIncremental 里
        // 「latest < _lastSequenceId 就整表重建」的分支一旦被误触，
        // 用户每执行一条命令就会看到整个日志列表闪一遍。
        // 所以这里交替调用两个写入入口（含满环环绕与 Clear），
        // 钉死 LatestSequenceId 严格单调递增、且 GetEntriesSince 只回新增条目。
        InMemoryLogSink sink = new(4); // 小容量，快速压出环绕
        long cursor = 0;

        for (var round = 0; round < 6; round++)
        {
            // 每轮交替写一日志一命令，模拟「控制台开着、后台同时刷日志、用户敲命令」
            sink.Emit(Log(LogEventLevel.Information, $"log{round}"));
            sink.AppendCommand(ConsoleEntryKind.CommandInput, $"> cmd{round}");
            sink.Emit(Log(LogEventLevel.Warning, $"warn{round}"));
            sink.AppendCommand(ConsoleEntryKind.CommandOutput, $"out{round}");

            long latest = sink.LatestSequenceId;
            Assert.Multiple(() =>
            {
                Assert.That(latest, Is.GreaterThan(cursor), $"第 {round} 轮序号未严格递增");
                Assert.That(latest, Is.EqualTo(cursor + 4), $"第 {round} 轮序号不是按写入条数递增");
            });

            IReadOnlyList<ConsoleLogEntry> delta = sink.GetEntriesSince(cursor);
            Assert.Multiple(() =>
            {
                Assert.That(delta.Count, Is.EqualTo(4), $"第 {round} 轮增量条数不对");
                Assert.That(Sequences(delta), Is.EqualTo(new long[]
                {
                    cursor + 1, cursor + 2, cursor + 3, cursor + 4,
                }), $"第 {round} 轮增量序号不连续");
            });

            cursor = latest;
        }

        // 环形缓冲满后继续写：序号仍然单调。注意此时游标已过期（早于缓冲里最旧那一条），
        // GetEntriesSince 按设计返回整个缓冲而不是 20 条——「宁多给也不少给」。
        // 这一点很关键：它证明增量同步在全量重建之外只有「多给」这一种退化，
        // 不会出现漏条目；而 SyncIncremental 的整表重建分支只由序号倒退触发，
        // 与游标过期无关。
        for (var i = 0; i < 20; i++) sink.Emit(Log(LogEventLevel.Information, $"overflow{i}"));
        long overflowLatest = sink.LatestSequenceId;
        Assert.Multiple(() =>
        {
            Assert.That(overflowLatest, Is.EqualTo(cursor + 20));
            Assert.That(sink.Count, Is.EqualTo(4), "满环后仍封顶在容量");
        });
        IReadOnlyList<ConsoleLogEntry> afterOverflow = sink.GetEntriesSince(cursor);
        Assert.Multiple(() =>
        {
            Assert.That(afterOverflow.Count, Is.EqualTo(4), "游标过期时返回整个缓冲");
            Assert.That(Sequences(afterOverflow),
                Is.EqualTo(new long[] { overflowLatest - 3, overflowLatest - 2, overflowLatest - 1, overflowLatest }),
                "过期游标拿回的是最新的 4 条");
        });
        cursor = overflowLatest;

        // Clear 刻意不复序号位——否则清屏后正在等增量的 UI 会把旧条目重渲染一遍
        sink.Clear();
        Assert.That(sink.LatestSequenceId, Is.EqualTo(cursor), "Clear 后序号位保持不动");

        sink.AppendCommand(ConsoleEntryKind.CommandInput, "> after-clear");
        Assert.Multiple(() =>
        {
            Assert.That(sink.LatestSequenceId, Is.EqualTo(cursor + 1));
            Assert.That(sink.GetEntriesSince(cursor).Count, Is.EqualTo(1));
        });
    }

    [Test]
    public void AppendCommand_EntriesGetInformationLevel()
    {
        Assert.That(Command(ConsoleEntryKind.CommandOutput, "x").Level, Is.EqualTo(LogEventLevel.Information));
    }

    [Test]
    public void Snapshot_ReturnsDetachedCopy()
    {
        // UI 层拿到副本后的处理必须无锁，因此快照不能是内部数组的视图
        InMemoryLogSink sink = new();
        sink.Emit(Log(LogEventLevel.Information, "a"));

        IReadOnlyList<ConsoleLogEntry> snapshot = sink.Snapshot();
        sink.Emit(Log(LogEventLevel.Information, "b"));

        Assert.That(snapshot.Count, Is.EqualTo(1), "快照不应随后续写入变化");
    }

    [Test]
    public void ConcurrentEmit_LosesNothingAndKeepsSequenceContiguous()
    {
        const int threads = 8;
        const int perThread = 250;
        InMemoryLogSink sink = new(threads * perThread);
        ConcurrentBag<Exception> errors = [];

        Parallel.For(0, threads, t =>
        {
            try
            {
                for (var i = 0; i < perThread; i++)
                    sink.Emit(Log(LogEventLevel.Information, $"t{t}-i{i}"));
            }
            catch (Exception e)
            {
                errors.Add(e);
            }
        });

        IReadOnlyList<ConsoleLogEntry> all = sink.Snapshot();
        Assert.Multiple(() =>
        {
            Assert.That(errors, Is.Empty);
            Assert.That(sink.Count, Is.EqualTo(threads * perThread));
            Assert.That(sink.LatestSequenceId, Is.EqualTo(threads * perThread));
            // 序号必须严格连续且无重复，否则增量同步会漏条目
            for (var i = 0; i < all.Count; i++)
                Assert.That(all[i].Sequence, Is.EqualTo(i + 1), $"第 {i} 条序号不连续");
        });
    }

    [Test]
    public void ConcurrentEmitAndRead_DoesNotThrow()
    {
        InMemoryLogSink sink = new(64);
        ConcurrentBag<Exception> errors = [];
        long observed = 0;
        Stopwatch stopwatch = Stopwatch.StartNew();

        Parallel.For(0, 4, _ =>
        {
            try
            {
                while (stopwatch.ElapsedMilliseconds < 300)
                {
                    sink.Emit(Log(LogEventLevel.Information, "x"));
                    // 这里不能用 `_ = xxx`：lambda 参数就叫 _，会被解析成给 int 形参赋值。
                    // 改为累加到一个局部量，顺带证明读取路径在并发写入下始终有值可取。
                    observed += sink.GetEntriesSince(0).Count + sink.Snapshot().Count + sink.Count;
                }
            }
            catch (Exception e)
            {
                errors.Add(e);
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(errors, Is.Empty);
            Assert.That(observed, Is.GreaterThan(0));
        });
    }

    [Test]
    public void NonPositiveCapacity_FallsBackToDefault()
    {
        Assert.That(new InMemoryLogSink(0).Capacity, Is.EqualTo(InMemoryLogSink.DefaultCapacity));
        Assert.That(new InMemoryLogSink(-5).Capacity, Is.EqualTo(InMemoryLogSink.DefaultCapacity));
    }
}
