namespace GalgameManager.Helpers.Phrase;

/// <summary>
/// 按需创建可释放资源，并用引用计数 + 空闲超时在无并发使用者时释放。
/// </summary>
internal sealed class IdleResourceHolder<T> where T : class, IDisposable
{
    private readonly object _lock = new();
    private readonly Func<T?> _factory;
    private readonly TimeSpan _idleTimeout;
    private T? _resource;
    private Task? _unloadTask;
    private int _activeLeases;

    public IdleResourceHolder(Func<T?> factory, TimeSpan idleTimeout)
    {
        _factory = factory;
        _idleTimeout = idleTimeout;
    }

    public T? Acquire()
    {
        lock (_lock)
        {
            if (_resource is null)
            {
                _resource = _factory();
                if (_resource is null) return null;
            }
            _activeLeases++;
            if (_unloadTask is null)
                _unloadTask = Task.Run(UnloadLoopAsync);
            return _resource;
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            if (_activeLeases > 0) _activeLeases--;
        }
    }

    private async Task UnloadLoopAsync()
    {
        while (true)
        {
            await Task.Delay(_idleTimeout).ConfigureAwait(false);
            T? resource;
            lock (_lock)
            {
                if (_activeLeases > 0) continue;
                resource = _resource;
                _resource = null;
                _unloadTask = null;
            }
            resource?.Dispose();
            return;
        }
    }
}
