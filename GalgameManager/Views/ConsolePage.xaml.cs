using System.Collections.Specialized;
using GalgameManager.Helpers;
using GalgameManager.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
namespace GalgameManager.Views;

public sealed partial class ConsolePage : Page
{
    private const double ScrollBottomThreshold = 2;
    private const double UserScrollAwayThreshold = 4;
    private static readonly TimeSpan UserScrollInputWindow = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ProgrammaticScrollSuppression = TimeSpan.FromMilliseconds(350);

    private ScrollViewer? _logScrollViewer;
    private double _lastVerticalOffset;
    private double _lastScrollableHeight;
    private DateTime _lastUserScrollInputUtc = DateTime.MinValue;
    private DateTime _suppressAwayUntilUtc = DateTime.MinValue;
    private PointerEventHandler? _logWheelHandler;
    private PointerEventHandler? _logPointerPressedHandler;
    private PointerEventHandler? _logPointerMovedHandler;

    private IReadOnlyList<string> _completionCandidates = [];
    private int _completionIndex = -1;
    private string _completionBaseInput = string.Empty;
    private string? _lastCompletionText;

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
        ViewModel.ProgrammaticScrollRequested -= OnProgrammaticScrollRequested;
        ViewModel.ProgrammaticScrollRequested += OnProgrammaticScrollRequested;
        ViewModel.AttachLogList(LogList);
        AttachLogScrollViewer();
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
        ViewModel.ProgrammaticScrollRequested -= OnProgrammaticScrollRequested;
        DetachLogScrollViewer();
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
                ResetCompletion();
                _ = ViewModel.SubmitCommand();
                break;
            case VirtualKey.Up:
                e.Handled = true;
                ResetCompletion();
                ViewModel.NavigateHistory(-1);
                MoveCaretToEnd();
                break;
            case VirtualKey.Down:
                e.Handled = true;
                ResetCompletion();
                ViewModel.NavigateHistory(1);
                MoveCaretToEnd();
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                ResetCompletion();
                ViewModel.CommandInput = string.Empty;
                break;
            case VirtualKey.Tab:
                e.Handled = true;
                HandleCompletion(IsShiftDown());
                break;
        }
    }

    private static bool IsShiftDown() =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down)
        == CoreVirtualKeyStates.Down;

    /// <summary>
    /// Tab 补全：单一命中直接补全并送光标到行尾；多命中先补公共前缀并回显候选，
    /// 之后继续按 Tab / Shift+Tab 在候选间循环。候选来自纯托管的
    /// <see cref="ConsoleCommandCompleter"/>，页面只负责维护循环状态与落地文本。
    /// </summary>
    private void HandleCompletion(bool reverse)
    {
        string current = CommandInputBox.Text ?? string.Empty;
        bool continuing = _completionCandidates.Count > 1 && _lastCompletionText == current;
        if (continuing)
        {
            if (_completionIndex < 0)
                _completionIndex = reverse ? _completionCandidates.Count - 1 : 0;
            else
                _completionIndex = (_completionIndex + (reverse ? -1 : 1) + _completionCandidates.Count)
                                   % _completionCandidates.Count;
            string text = ConsoleCommandCompleter.ApplyCandidate(_completionBaseInput,
                _completionCandidates[_completionIndex]);
            ApplyCompletionText(text);
            _lastCompletionText = text;
            return;
        }

        IReadOnlyList<string> candidates = ConsoleCommandCompleter.GetCandidates(current);
        _completionCandidates = candidates;
        _completionBaseInput = current;
        _completionIndex = -1;
        _lastCompletionText = null;

        if (candidates.Count == 0) return;
        if (candidates.Count == 1)
        {
            string completed = ConsoleCommandCompleter.ApplyCandidate(current, candidates[0]);
            _completionCandidates = [];
            ApplyCompletionText(completed);
            return;
        }

        string commonPrefix = ConsoleCommandCompleter.GetCommonPrefix(candidates);
        string extended = ConsoleCommandCompleter.ReplaceCurrentToken(current, commonPrefix, appendSpace: false);
        if (extended.Length > current.Length)
        {
            ApplyCompletionText(extended);
            _lastCompletionText = extended;
        }
        else
        {
            _lastCompletionText = current;
        }
        ViewModel.ShowCompletionCandidates(candidates);
    }

    private void ApplyCompletionText(string text)
    {
        ViewModel.CommandInput = text;
        CommandInputBox.SelectionStart = text.Length;
    }

    private void ResetCompletion()
    {
        _completionCandidates = [];
        _completionBaseInput = string.Empty;
        _completionIndex = -1;
        _lastCompletionText = null;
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

    private void CtrlF_OnInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        KeywordBox.Focus(FocusState.Programmatic);
        KeywordBox.SelectAll();
    }

    private void CtrlL_OnInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ViewModel.ClearCommand.Execute(null);
    }

    private void KeywordBox_OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        ViewModel.Keyword = string.Empty;
    }

    private void AttachLogScrollViewer()
    {
        DetachLogScrollViewer();
        _logScrollViewer = FindDescendantScrollViewer(LogList);
        if (_logScrollViewer is null) return;
        _lastVerticalOffset = _logScrollViewer.VerticalOffset;
        _lastScrollableHeight = _logScrollViewer.ScrollableHeight;
        _logScrollViewer.ViewChanged += LogScrollViewer_OnViewChanged;
        _logScrollViewer.DirectManipulationStarted += LogScrollViewer_OnDirectManipulationStarted;
        _logScrollViewer.DirectManipulationCompleted += LogScrollViewer_OnDirectManipulationCompleted;
        _logWheelHandler = LogScrollViewer_OnPointerWheelChanged;
        _logPointerPressedHandler = LogScrollViewer_OnPointerPressed;
        _logPointerMovedHandler = LogScrollViewer_OnPointerMoved;
        _logScrollViewer.AddHandler(UIElement.PointerWheelChangedEvent, _logWheelHandler, handledEventsToo: true);
        _logScrollViewer.AddHandler(UIElement.PointerPressedEvent, _logPointerPressedHandler, handledEventsToo: true);
        _logScrollViewer.AddHandler(UIElement.PointerMovedEvent, _logPointerMovedHandler, handledEventsToo: true);
        LogList.KeyDown += LogList_OnKeyDown;
        LogList.SizeChanged += LogList_OnSizeChanged;
        ViewModel.Entries.CollectionChanged += Entries_OnCollectionChanged;
        if (_logScrollViewer.VerticalOffset >= _logScrollViewer.ScrollableHeight - ScrollBottomThreshold)
            ViewModel.NotifyScrolledToBottom();
    }

    private void DetachLogScrollViewer()
    {
        if (_logScrollViewer is not null)
        {
            _logScrollViewer.ViewChanged -= LogScrollViewer_OnViewChanged;
            _logScrollViewer.DirectManipulationStarted -= LogScrollViewer_OnDirectManipulationStarted;
            _logScrollViewer.DirectManipulationCompleted -= LogScrollViewer_OnDirectManipulationCompleted;
            if (_logWheelHandler is not null)
                _logScrollViewer.RemoveHandler(UIElement.PointerWheelChangedEvent, _logWheelHandler);
            if (_logPointerPressedHandler is not null)
                _logScrollViewer.RemoveHandler(UIElement.PointerPressedEvent, _logPointerPressedHandler);
            if (_logPointerMovedHandler is not null)
                _logScrollViewer.RemoveHandler(UIElement.PointerMovedEvent, _logPointerMovedHandler);
        }
        _logWheelHandler = null;
        _logPointerPressedHandler = null;
        _logPointerMovedHandler = null;
        LogList.KeyDown -= LogList_OnKeyDown;
        LogList.SizeChanged -= LogList_OnSizeChanged;
        ViewModel.Entries.CollectionChanged -= Entries_OnCollectionChanged;
        _logScrollViewer = null;
    }

    private void OnProgrammaticScrollRequested() => MarkProgrammaticScroll();

    private void LogList_OnSizeChanged(object sender, SizeChangedEventArgs e) => MarkProgrammaticScroll();

    private void Entries_OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        MarkProgrammaticScroll();

    private void LogList_OnKeyDown(object sender, KeyRoutedEventArgs e) => MarkUserScrollInput();

    private void LogScrollViewer_OnPointerWheelChanged(object sender, PointerRoutedEventArgs e) =>
        MarkUserScrollInput();

    private void LogScrollViewer_OnPointerPressed(object sender, PointerRoutedEventArgs e) =>
        MarkUserScrollInput();

    private void LogScrollViewer_OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.IsInContact) MarkUserScrollInput();
    }

    private void LogScrollViewer_OnDirectManipulationStarted(object? sender, object e) =>
        MarkUserScrollInput();

    private void LogScrollViewer_OnDirectManipulationCompleted(object? sender, object e) =>
        MarkUserScrollInput();

    private void MarkUserScrollInput() => _lastUserScrollInputUtc = DateTime.UtcNow;

    private void MarkProgrammaticScroll() => _suppressAwayUntilUtc = DateTime.UtcNow + ProgrammaticScrollSuppression;

    /// <summary>
    /// 区分程序性滚动与用户滚动：集合/尺寸/ScrollIntoView 引发的布局变化只更新偏移量，
    /// 不把「离开底部」状态置真；只有近期存在真实用户输入（滚轮/拖拽/触摸/键盘）
    /// 且向上滚动超过阈值时才调用 <see cref="ConsoleViewModel.NotifyUserScrolledAway"/>。
    /// </summary>
    private void LogScrollViewer_OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_logScrollViewer is null) return;
        double offset = _logScrollViewer.VerticalOffset;
        double scrollableHeight = _logScrollViewer.ScrollableHeight;
        if (Math.Abs(scrollableHeight - _lastScrollableHeight) > 0.5)
        {
            _lastScrollableHeight = scrollableHeight;
            MarkProgrammaticScroll();
        }

        if (scrollableHeight <= 0 || offset >= scrollableHeight - ScrollBottomThreshold)
        {
            ViewModel.NotifyScrolledToBottom();
            _lastVerticalOffset = offset;
            return;
        }

        DateTime now = DateTime.UtcNow;
        bool userInputRecent = now - _lastUserScrollInputUtc <= UserScrollInputWindow;
        bool suppressed = now < _suppressAwayUntilUtc;
        if (userInputRecent && !suppressed && offset < _lastVerticalOffset - UserScrollAwayThreshold)
            ViewModel.NotifyUserScrolledAway();

        _lastVerticalOffset = offset;
    }

    private static ScrollViewer? FindDescendantScrollViewer(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer) return viewer;
            if (FindDescendantScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }
}
