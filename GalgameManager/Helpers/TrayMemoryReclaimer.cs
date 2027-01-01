using System.Runtime;
using System.Runtime.InteropServices;

namespace GalgameManager.Helpers;

/// <summary>
/// 窗口隐藏至系统托盘后的防抖内存回收器。<br/>
/// 托盘期间依次执行 UI 侧缓存释放、紧缩 GC 与进程工作集裁剪；
/// 若用户在延迟窗口或回收前恢复窗口，立即取消以避免与首帧渲染竞争。
/// </summary>
internal sealed class TrayMemoryReclaimer : IDisposable
{
    private static readonly TimeSpan DefaultFollowUpDelay = TimeSpan.FromMilliseconds(2500);

    private readonly TimeSpan _delay;
    private readonly TimeSpan _followUpDelay;
    private readonly Func<CancellationToken, Task<bool>> _trimUiAsync;
    private readonly Action _reclaimBackground;
    private readonly Action? _followUpReclaim;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;

    public TrayMemoryReclaimer(
        TimeSpan delay,
        Func<CancellationToken, Task<bool>> trimUiAsync,
        Action? reclaimBackground = null,
        TimeSpan? followUpDelay = null,
        Action? followUpReclaim = null)
    {
        _delay = delay;
        _trimUiAsync = trimUiAsync;
        _reclaimBackground = reclaimBackground ?? DefaultReclaimBackground;
        _followUpDelay = followUpDelay ?? (reclaimBackground is null ? DefaultFollowUpDelay : TimeSpan.Zero);
        _followUpReclaim = followUpReclaim ?? (reclaimBackground is null ? DefaultFollowUpReclaim : null);
    }

    public Task Schedule()
    {
        CancellationTokenSource cts = new();
        CancellationTokenSource? old;
        lock (_lock)
        {
            old = _cts;
            _cts = cts;
        }

        old?.Cancel();
        old?.Dispose();
        return RunAsync(cts);
    }

    public void Cancel()
    {
        CancellationTokenSource? old;
        lock (_lock)
        {
            old = _cts;
            _cts = null;
        }

        old?.Cancel();
        old?.Dispose();
    }

    private async Task RunAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_delay, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!IsCurrent(cts) || cts.IsCancellationRequested) return;

        bool shouldContinue;
        try
        {
            shouldContinue = await _trimUiAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            shouldContinue = false;
        }

        if (!shouldContinue || !IsCurrent(cts) || cts.IsCancellationRequested) return;

        try
        {
            _reclaimBackground();
            if (_followUpReclaim is not null && _followUpDelay > TimeSpan.Zero)
            {
                // WinUI 异步释放被驱逐页面的原生 COM/DComp 对象后会二次触发页故障，稍后补做一次轻量裁剪。
                await Task.Delay(_followUpDelay, cts.Token).ConfigureAwait(false);
                if (IsCurrent(cts) && !cts.IsCancellationRequested)
                    _followUpReclaim();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // 托盘内存裁剪为尽力而为，不能影响后台驻留或恢复流程。
        }
        finally
        {
            ClearIfCurrent(cts);
            cts.Dispose();
        }
    }

    private bool IsCurrent(CancellationTokenSource cts)
    {
        lock (_lock)
            return ReferenceEquals(_cts, cts);
    }

    private void ClearIfCurrent(CancellationTokenSource cts)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_cts, cts))
                _cts = null;
        }
    }

    internal static void DefaultReclaimBackground()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        TryTrimWorkingSet();
    }

    internal static void DefaultFollowUpReclaim()
    {
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        TryTrimWorkingSet();
    }

    internal static bool TryTrimWorkingSet()
    {
        try
        {
            return K32EmptyWorkingSet(GetCurrentProcess());
        }
        catch
        {
            return false;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32EmptyWorkingSet(nint hProcess);

    public void Dispose() => Cancel();
}
