using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
namespace GalgameManager.Views;

public sealed partial class ConsolePage : Page
{
    public ConsoleViewModel ViewModel
    {
        get;
    }

    public ConsolePage()
    {
        ViewModel = App.GetService<ConsoleViewModel>();
        InitializeComponent();
    }

    /// <summary>
    /// 把日志列表的引用交给 ViewModel，让它能在自动滚底时调 <c>ScrollIntoView</c>。<br/>
    /// 同时恢复刷新定时器并应用当前主题色板：<c>Unloaded</c> 会停表，若页面未经
    /// <c>OnNavigatedTo</c> 直接重新 <c>Loaded</c>（窗口从托盘恢复等），这里必须把定时器
    /// 重新拉起来；<see cref="ConsoleViewModel.StartTimer"/> 幂等，不会创建重复定时器。
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.AttachLogList(LogList);
        ConsoleListItem.ApplyTheme(ActualTheme);
        ViewModel.StartTimer();
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args) =>
        ConsoleListItem.ApplyTheme(sender.ActualTheme);

    /// <summary>
    /// 页面卸载时除摘掉 <c>ListView</c> 引用外，一并停掉刷新定时器。<br/>
    /// <b>为什么这里也要停</b>：<see cref="ConsoleViewModel.OnNavigatedFrom"/> 只在
    /// Frame 主动导航离开时被调用，而 <c>Unloaded</c> 覆盖的场景更广——
    /// 窗口最小化到托盘后内容被卸载、父容器被移除、以及某些导航实现先卸载旧页
    /// 再触发导航回调。漏掉任一条路径，定时器就会在页面不可见期间继续空转。<br/>
    /// <see cref="ConsoleViewModel.StopTimer"/> 是幂等的（null 检查 + 解绑 + Stop），
    /// 与 <see cref="ConsoleViewModel.OnNavigatedFrom"/> 重复调用不会重复解绑或抛异常，
    /// 因此两条路径并存是安全的。
    /// </summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.DetachLogList();
        ViewModel.StopTimer();
    }

    /// <summary>
    /// Mini CLI 的键盘处理：Enter 执行，Up/Down 翻命令历史。<br/>
    /// <see cref="KeyRoutedEventArgs.Handled"/> 必须置 true，否则 Enter 会被
    /// 父容器当成「确认」继续冒泡，在对话框宿主里会直接关掉页面。
    /// </summary>
    private void CommandInputBox_OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                ViewModel.SubmitCommand();
                break;
            case VirtualKey.Up:
                e.Handled = true;
                ViewModel.NavigateHistory(-1);
                MoveCaretToEnd();
                break;
            case VirtualKey.Down:
                e.Handled = true;
                ViewModel.NavigateHistory(1);
                MoveCaretToEnd();
                break;
        }
    }

    /// <summary>
    /// 翻历史后把光标送到行尾。不回送的话光标停在开头，用户接着打字会把历史命令插到前面去。
    /// </summary>
    private void MoveCaretToEnd() => CommandInputBox.SelectionStart = CommandInputBox.Text.Length;

    private void CopyMessage_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ConsoleListItem item })
            ViewModel.CopyEntryText(item.BuildMessageText());
    }

    private void CopyFullEntry_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ConsoleListItem item })
            ViewModel.CopyEntryText(item.BuildFullText());
    }
}
