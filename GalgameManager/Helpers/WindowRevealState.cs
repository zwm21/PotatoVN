namespace GalgameManager.Helpers;

internal sealed class WindowRevealState
{
    private long _generation;

    public long Begin() => Interlocked.Increment(ref _generation);

    public void Cancel() => Interlocked.Increment(ref _generation);

    public bool IsCurrent(long generation) => Volatile.Read(ref _generation) == generation;

    public static bool ShouldCloakOnRestore(
        bool isVisibleOnScreen,
        bool isMinimized,
        bool isContentHidden,
        bool hasPendingCloak) =>
        !isVisibleOnScreen || isMinimized || isContentHidden || hasPendingCloak;
}
