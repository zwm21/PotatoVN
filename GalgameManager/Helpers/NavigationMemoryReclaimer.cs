using GalgameManager.Helpers.Converter;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Helpers;

/// <summary>
/// 导航离开非缓存页面后的防抖后台回收调度器。<br/>
/// 每次新导航都会重置计时，避免连续切页时堆积多个回收任务；回收本身在线程池执行，
/// 不会阻塞 UI 转场。
/// </summary>
internal sealed class NavigationMemoryReclaimer : IDisposable
{
    private readonly TimeSpan _delay;
    private readonly Action _collect;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;

    public NavigationMemoryReclaimer(TimeSpan delay, Action? collect = null)
    {
        _delay = delay;
        _collect = collect ?? DefaultCollect;
    }

    private static void DefaultCollect()
    {
        ImagePathBitmapCache.Instance.Trim();
        GC.Collect(2, GCCollectionMode.Forced, blocking: false);
    }

    /// <summary>
    /// 仅当开启了内存优化且离开的是非缓存页面（默认 <see cref="NavigationCacheMode.Disabled"/>）时才回收。
    /// </summary>
    public static bool ShouldSchedule(bool memoryImprove, NavigationCacheMode cacheMode) =>
        memoryImprove && cacheMode == NavigationCacheMode.Disabled;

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

        lock (_lock)
        {
            if (!ReferenceEquals(_cts, cts)) return;
            _cts = null;
        }

        cts.Dispose();
        _collect();
    }

    public void Dispose() => Cancel();
}
