using GalgameManager.Enums;

namespace GalgameManager.Helpers;

public enum TrayLeftClickAction
{
    None,
    BringToFront,
    MinimizeToTray,
}

/// <summary>
/// 跟踪主窗口是否仍是任务栏/托盘之前的最后一个应用前台窗口。<br/>
/// 点击任务栏或 Win11 托盘溢出面板时 Explorer 会先抢走前台焦点，
/// 因此必须忽略壳层托盘窗口的焦点切换，才能区分「从前台点托盘」和「从后台应用点托盘」。
/// </summary>
public sealed class TrayForegroundTracker
{
    public bool WasMainWindowLastAppForeground { get; private set; }

    public void Reset(bool isMainWindowForeground) =>
        WasMainWindowLastAppForeground = isMainWindowForeground;

    public void OnForegroundWindowChanged(bool isMainOrOwned, bool isTaskbarOrTrayOrEmpty)
    {
        if (isTaskbarOrTrayOrEmpty) return;
        WasMainWindowLastAppForeground = isMainOrOwned;
    }

    public void OnMainWindowActivated(bool isActivated, bool isForegroundMainOrOwned, bool isForegroundTaskbarOrTrayOrEmpty)
    {
        if (isActivated)
        {
            WasMainWindowLastAppForeground = true;
            return;
        }

        if (!isForegroundTaskbarOrTrayOrEmpty && !isForegroundMainOrOwned)
            WasMainWindowLastAppForeground = false;
    }

    public void OnMainWindowHiddenToTray() =>
        WasMainWindowLastAppForeground = false;
}

public static class TrayWindowToggleHelper
{
    public static bool IsTaskbarOrTrayWindowClass(string? className) =>
        IsTaskbarOrTrayWindowClass(className.AsSpan());

    public static bool IsTaskbarOrTrayWindowClass(ReadOnlySpan<char> className) =>
        className.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
        || className.Equals("Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase)
        || className.Equals("NotifyIconOverflowWindow", StringComparison.OrdinalIgnoreCase)
        || className.Equals("TopLevelWindowForOverflowXamlIsland", StringComparison.OrdinalIgnoreCase);

    public static TrayLeftClickAction DecideLeftClickAction(
        WindowMode status,
        bool hasMainWindow,
        bool isVisible,
        bool isMinimized,
        bool isForegroundMainOrOwned,
        bool isForegroundTaskbarOrEmpty,
        bool wasMainWindowLastAppForeground,
        bool canHideMainWindow)
    {
        if (!hasMainWindow || status == WindowMode.Booting || status == WindowMode.Close)
            return TrayLeftClickAction.None;

        if (status == WindowMode.SystemTray || !isVisible || isMinimized)
            return TrayLeftClickAction.BringToFront;

        var isMainInForeground = isForegroundMainOrOwned
                                 || (isForegroundTaskbarOrEmpty && wasMainWindowLastAppForeground);

        if (isMainInForeground)
            return canHideMainWindow ? TrayLeftClickAction.MinimizeToTray : TrayLeftClickAction.BringToFront;

        return TrayLeftClickAction.BringToFront;
    }
}
