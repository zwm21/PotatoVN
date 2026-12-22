namespace GalgameManager.Helpers;

internal sealed class WindowRevealState
{
    private long _generation;

    public long Begin() => Interlocked.Increment(ref _generation);

    public void Cancel() => Interlocked.Increment(ref _generation);

    public bool IsCurrent(long generation) => Volatile.Read(ref _generation) == generation;
}
