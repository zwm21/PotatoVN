using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace GalgameManager.Helpers;

/// <summary>
/// 控制台日志流里的一条记录。<br/>
/// <b>不可变</b>：在 <see cref="InMemoryLogSink.Emit"/> 里一次性渲染完再入环，
/// 缓冲中不滞留原始 <see cref="LogEvent"/>——那样会把整个 Serilog 事件对象图
/// （含属性字典、异常栈）钉在内存里，且 UI 线程取快照时还要再渲染一次。
/// </summary>
/// <param name="Sequence">单调递增序号，从 1 起步。满环环绕后依然递增，用作增量同步游标。</param>
/// <param name="Timestamp">日志事件时间戳（本地时间）。</param>
/// <param name="Level">日志级别；命令回显统一记 <see cref="LogEventLevel.Information"/>。</param>
/// <param name="Kind">条目种类：日志或命令回显。</param>
/// <param name="Message">已渲染好的消息文本。</param>
/// <param name="Exception">异常的 <c>ToString()</c>；无异常为 <c>null</c>。</param>
public sealed record ConsoleLogEntry(
    long Sequence,
    DateTime Timestamp,
    LogEventLevel Level,
    ConsoleEntryKind Kind,
    string Message,
    string? Exception);

/// <summary>控制台条目的种类。命令回显豁免日志级别筛选。</summary>
public enum ConsoleEntryKind
{
    /// <summary>普通 Serilog 日志。</summary>
    Log,

    /// <summary>用户输入的命令原文（回显）。</summary>
    CommandInput,

    /// <summary>命令的标准输出。</summary>
    CommandOutput,

    /// <summary>命令的错误输出。</summary>
    CommandError,
}

/// <summary>
/// 定长环形缓冲的 Serilog 内存 Sink，供「控制台」页显示实时日志流。<br/>
/// 设计要点：<br/>
/// · <b>预渲染</b>：<see cref="Emit"/> 里直接渲染成不可变 <see cref="ConsoleLogEntry"/>，
///   不持有原始 <see cref="LogEvent"/>；<br/>
/// · <b>单调游标</b>：每条记录分配递增 <see cref="ConsoleLogEntry.Sequence"/>，
///   增量同步用 <see cref="GetEntriesSince"/> 而不是列表下标——满环环绕后下标比对会失效；<br/>
/// · <b>日志与命令回显共用同一缓冲</b>：命令通过 <see cref="AppendCommand"/> 写入，
///   切筛选条件重绘列表时不会把已有命令回显冲掉；<br/>
/// · <b>线程安全</b>：内部一把锁同时保护缓冲、游标与序号，快照在锁内一次拷贝完成，
///   UI 线程拿到副本后的处理完全无锁。
/// </summary>
public sealed class InMemoryLogSink : ILogEventSink
{
    /// <summary>默认缓冲容量。</summary>
    public const int DefaultCapacity = 2000;

    private readonly object _lock = new();
    private readonly ConsoleLogEntry?[] _buffer;
    private readonly int _capacity;

    /// <summary>缓冲中最早一条的位置（环的起点）。</summary>
    private int _head;

    /// <summary>缓冲中已存条目数，未满环时等于已写入总数。</summary>
    private int _count;

    /// <summary>已分配的最大序号；0 表示还没写入过任何条目。</summary>
    private long _latestSequenceId;

    public InMemoryLogSink() : this(DefaultCapacity)
    {
    }

    public InMemoryLogSink(int capacity)
    {
        _capacity = capacity > 0 ? capacity : DefaultCapacity;
        _buffer = new ConsoleLogEntry?[_capacity];
    }

    /// <summary>缓冲容量。</summary>
    public int Capacity => _capacity;

    /// <summary>当前缓冲中的条目数（不超过 <see cref="Capacity"/>）。</summary>
    public int Count
    {
        get
        {
            lock (_lock) return _count;
        }
    }

    /// <summary>最新一条的序号；从未写入过为 0。</summary>
    public long LatestSequenceId
    {
        get
        {
            lock (_lock) return _latestSequenceId;
        }
    }

    /// <summary>
    /// Serilog 回调：渲染并写入环形缓冲。<br/>
    /// 只在锁内做一次渲染 + 一次入环，不做任何 IO 与 UI 调度；
    /// 渲染失败也不能让它冒出去打断调用方（Serilog 的 Sink 异常会污染日志管道）。
    /// </summary>
    public void Emit(LogEvent logEvent)
    {
        try
        {
            ConsoleLogEntry entry;
            lock (_lock)
            {
                entry = new ConsoleLogEntry(
                    ++_latestSequenceId,
                    logEvent.Timestamp.LocalDateTime,
                    logEvent.Level,
                    ConsoleEntryKind.Log,
                    logEvent.RenderMessage(),
                    logEvent.Exception?.ToString());
                Append(entry);
            }
        }
        catch (Exception e)
        {
            // Sink 内部异常绝不能再抛回 Serilog 管道；同时也打不出日志（会递归），
            // 因此只能静默——InMemoryLogSink 是纯诊断组件，坏了不该影响主程序。
            _ = e;
        }
    }

    /// <summary>
    /// 写入一条命令回显（输入原文 / 标准输出 / 错误输出）。<br/>
    /// 与日志共用同一环形缓冲与同一套序号，因此切换筛选条件重绘时命令回显不会消失。
    /// </summary>
    public void AppendCommand(ConsoleEntryKind kind, string message)
    {
        lock (_lock)
        {
            Append(new ConsoleLogEntry(
                ++_latestSequenceId,
                DateTime.Now,
                LogEventLevel.Information,
                kind,
                message ?? string.Empty,
                null));
        }
    }

    /// <summary>
    /// 入环。调用方必须已持有 <see cref="_lock"/>。<br/>
    /// 未满时写到尾部；已满时新条目正好落在最旧槽上，覆写后把起点后移一位。
    /// </summary>
    private void Append(ConsoleLogEntry entry)
    {
        if (_count < _capacity)
        {
            _buffer[(_head + _count) % _capacity] = entry;
            _count++;
        }
        else
        {
            // 已满：写入位置就是 (_head + _count) % _capacity == _head，即最旧槽。
            // 覆写它之后起点前移，最旧的变成原来第二条。
            _buffer[_head] = entry;
            _head = (_head + 1) % _capacity;
        }
    }

    /// <summary>
    /// 取序号大于 <paramref name="afterSequenceId"/> 的全部条目，按序号升序。<br/>
    /// 传 0 取全量；传上一次拿到的最大序号即完成增量同步。<br/>
    /// <paramref name="afterSequenceId"/> 早于已被淘汰的最旧序号时，返回当前缓冲全量
    /// （此时增量已不可靠，宁多给也不少给）。
    /// </summary>
    public IReadOnlyList<ConsoleLogEntry> GetEntriesSince(long afterSequenceId)
    {
        lock (_lock)
        {
            List<ConsoleLogEntry> result = [];
            if (_count == 0) return result;
            long oldest = _buffer[_head]!.Sequence;
            if (afterSequenceId < oldest - 1) afterSequenceId = oldest - 1;
            for (var i = 0; i < _count; i++)
            {
                ConsoleLogEntry entry = _buffer[(_head + i) % _capacity]!;
                if (entry.Sequence > afterSequenceId) result.Add(entry);
            }
            return result;
        }
    }

    /// <summary>取当前缓冲全量，按序号升序。</summary>
    public IReadOnlyList<ConsoleLogEntry> Snapshot()
    {
        lock (_lock)
        {
            List<ConsoleLogEntry> result = new(_count);
            for (var i = 0; i < _count; i++)
                result.Add(_buffer[(_head + i) % _capacity]!);
            return result;
        }
    }

    /// <summary>
    /// 清空缓冲。<b>不复序号位</b>——继续从当前 <see cref="LatestSequenceId"/> 往后走，
    /// 这样「清屏后正在等待增量的 UI」不会把清屏前的旧条目重新渲染一遍。
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_buffer, 0, _capacity);
            _head = 0;
            _count = 0;
        }
    }
}
