namespace GalgameManager.Helpers;

/// <summary>
/// 按 key 串行执行后台任务：同一 key 严格按入队顺序执行，前序失败不阻断后续任务。
/// </summary>
internal static class SerialTaskQueue
{
    private static readonly object GateLock = new();
    private static readonly Dictionary<string, Gate> Gates = new(StringComparer.OrdinalIgnoreCase);

    public static Task Enqueue(string key, Action action)
    {
        lock (GateLock)
        {
            if (!Gates.TryGetValue(key, out Gate? gate))
            {
                gate = new Gate();
                Gates.Add(key, gate);
            }
            Task previous = gate.Tail;
            Task task = RunAfterAsync(previous, action);
            gate.Tail = task;
            _ = task.ContinueWith(_ =>
            {
                lock (GateLock)
                {
                    if (ReferenceEquals(gate.Tail, task))
                        Gates.Remove(key);
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private static async Task RunAfterAsync(Task previous, Action action)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 前序任务失败不应阻断后续同 key 任务
        }
        await Task.Run(action).ConfigureAwait(false);
    }

    private sealed class Gate
    {
        public Task Tail = Task.CompletedTask;
    }
}
