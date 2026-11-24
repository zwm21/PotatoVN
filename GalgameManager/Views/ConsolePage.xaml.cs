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
    /// 对称地在 <see cref="OnUnloaded"/> 里摘掉——Frame 会缓存页面实例，
    /// 引用不摘的话 ViewModel 会一直持有一个已经卸载的 ListView。
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e) => ViewModel.AttachLogList(LogList);

    private void OnUnloaded(object sender, RoutedEventArgs e) => ViewModel.DetachLogList();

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
}
