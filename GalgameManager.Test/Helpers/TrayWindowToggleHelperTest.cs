using GalgameManager.Enums;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class TrayWindowToggleHelperTest
{
    [TestCase("Shell_TrayWnd", true)]
    [TestCase("Shell_SecondaryTrayWnd", true)]
    [TestCase("NotifyIconOverflowWindow", true)]
    [TestCase("TopLevelWindowForOverflowXamlIsland", true)]
    [TestCase("shell_traywnd", true)]
    [TestCase("Chrome_WidgetWin_1", false)]
    [TestCase("CabinetWClass", false)]
    [TestCase("Progman", false)]
    [TestCase("WorkerW", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsTaskbarOrTrayWindowClass_ShouldMatchOnlyShellTaskbarAndTrayOverflow(string? className, bool expected)
    {
        Assert.That(TrayWindowToggleHelper.IsTaskbarOrTrayWindowClass(className), Is.EqualTo(expected));
    }

    [Test]
    public void DecideLeftClickAction_ShouldReturnNone_WhenNoMainWindowOrBootingOrClosing()
    {
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: false, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: true, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: true, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.None));

        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Booting, hasMainWindow: true, isVisible: false, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: false, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.None));

        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Close, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: true, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: true, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.None));
    }

    [Test]
    public void DecideLeftClickAction_ShouldBringToFront_WhenHiddenInTrayOrNotVisibleOrMinimized()
    {
        // 从托盘隐藏态恢复
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.SystemTray, hasMainWindow: true, isVisible: false, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: false, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));

        // 即使历史标记尚未清除，只要窗口被最小化也必须恢复到前台
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: true,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: true, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));

        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Minimize, hasMainWindow: true, isVisible: true, isMinimized: true,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: false, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));

        // 被 DWM 隐藏（例如在另一虚拟桌面）时也必须恢复到前台
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: false, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: true, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));
    }

    [Test]
    public void DecideLeftClickAction_ShouldBringToFront_WhenOtherWindowIsInForeground()
    {
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: true, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));

        // 其他应用在前台时打开 Win11 托盘溢出面板再点击图标
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: false, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));
    }

    [Test]
    public void DecideLeftClickAction_ShouldMinimizeToTray_WhenMainWindowIsForeground()
    {
        // 焦点仍在主窗口或附属窗口上
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: true, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: false, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.MinimizeToTray));

        // 主窗口原本在前台，点击任务栏或溢出面板导致壳层短暂抢走焦点
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: true, canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.MinimizeToTray));
    }

    [Test]
    public void DecideLeftClickAction_ShouldBringToFront_WhenMainWindowIsDisabledByModalDialog()
    {
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: true, isForegroundTaskbarOrEmpty: false,
            wasMainWindowLastAppForeground: true, canHideMainWindow: false), Is.EqualTo(TrayLeftClickAction.BringToFront));
    }

    [Test]
    public void ForegroundTracker_ShouldIgnoreTaskbarAndOverflowChanges_AndTrackAppSwitches()
    {
        TrayForegroundTracker tracker = new();
        tracker.Reset(isMainWindowForeground: true);
        Assert.That(tracker.WasMainWindowLastAppForeground, Is.True);

        // 打开 Win11 托盘溢出面板（TopLevelWindowForOverflowXamlIsland）：不应抹掉主窗口刚处于前台的事实
        tracker.OnForegroundWindowChanged(isMainOrOwned: false, isTaskbarOrTrayOrEmpty: true);
        tracker.OnMainWindowActivated(isActivated: false, isForegroundMainOrOwned: false, isForegroundTaskbarOrTrayOrEmpty: true);
        Assert.That(tracker.WasMainWindowLastAppForeground, Is.True);

        // 用户改点其他应用（如浏览器）：必须立即切为 false
        tracker.OnForegroundWindowChanged(isMainOrOwned: false, isTaskbarOrTrayOrEmpty: false);
        Assert.That(tracker.WasMainWindowLastAppForeground, Is.False);

        // 在其他应用前打开溢出面板，再点托盘：应触发置前而非最小化
        tracker.OnForegroundWindowChanged(isMainOrOwned: false, isTaskbarOrTrayOrEmpty: true);
        Assert.That(tracker.WasMainWindowLastAppForeground, Is.False);
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: tracker.WasMainWindowLastAppForeground,
            canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));
    }

    [Test]
    public void ForegroundTracker_FullCycle_BackgroundToForegroundToTrayAndBack()
    {
        TrayForegroundTracker tracker = new();
        tracker.Reset(isMainWindowForeground: false);

        // 1. 后台时点击托盘 -> 置前
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: tracker.WasMainWindowLastAppForeground,
            canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));
        tracker.Reset(isMainWindowForeground: true);

        // 2. 前台时点击托盘 -> 最小化到托盘（隐藏窗口与任务栏图标）
        tracker.OnForegroundWindowChanged(isMainOrOwned: false, isTaskbarOrTrayOrEmpty: true);
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.Normal, hasMainWindow: true, isVisible: true, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: tracker.WasMainWindowLastAppForeground,
            canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.MinimizeToTray));
        tracker.OnMainWindowHiddenToTray();
        Assert.That(tracker.WasMainWindowLastAppForeground, Is.False);

        // 3. 最小化到托盘后再次点击托盘 -> 恢复到前台
        Assert.That(TrayWindowToggleHelper.DecideLeftClickAction(
            WindowMode.SystemTray, hasMainWindow: true, isVisible: false, isMinimized: false,
            isForegroundMainOrOwned: false, isForegroundTaskbarOrEmpty: true,
            wasMainWindowLastAppForeground: tracker.WasMainWindowLastAppForeground,
            canHideMainWindow: true), Is.EqualTo(TrayLeftClickAction.BringToFront));
    }
}
