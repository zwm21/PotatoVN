using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.WinUI.Animations;

using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Views;

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Services;

// For more information on navigation between pages see
// https://github.com/microsoft/TemplateStudio/blob/main/docs/WinUI/navigation.md
public class NavigationService : INavigationService
{
    private const int MemoryImproveFrameCacheSize = 3;
    private const int DefaultFrameCacheSize = 8;

    private readonly IPageService _pageService;
    private readonly NavigationMemoryReclaimer _memoryReclaimer = new(TimeSpan.FromSeconds(1.5));
    private object? _lastParameterUsed;
    private Frame? _frame;
    private volatile bool _isMemoryImprove;
    private (string pageKey, object? param, bool clearNavigation)? _lastFailedNavigation;
    private Stack<string?> _historyTitles = [];

    public event NavigatedEventHandler? Navigated;

    public Frame? Frame
    {
        get
        {
            if (_frame == null)
            {
                _frame = App.MainWindow!.Content as Frame;
                RegisterFrameEvents();
            }

            return _frame;
        }

        set
        {
            UnregisterFrameEvents();
            _frame = value;
            RegisterFrameEvents();
        }
    }

    [MemberNotNullWhen(true, nameof(Frame), nameof(_frame))]
    public bool CanGoBack => Frame != null && Frame.CanGoBack;

    public NavigationService(IPageService pageService, ILocalSettingsService localSettingsService)
    {
        _pageService = pageService;
        _pageService.OnInit += () =>
        {
            if (_lastFailedNavigation is null) return;
            NavigateTo(_lastFailedNavigation.Value.pageKey, _lastFailedNavigation.Value.param,
                _lastFailedNavigation.Value.clearNavigation);
        };
        localSettingsService.OnSettingChanged += OnSettingChanged;
        // ReadSettingAsync 在非大值路径必须同步返回；这里额外用 IsCompletedSuccessfully 兜底，避免构造期阻塞死锁。
        Task<bool> memoryImproveTask = localSettingsService.ReadSettingAsync<bool>(KeyValues.MemoryImprove);
        if (memoryImproveTask.IsCompletedSuccessfully)
            _isMemoryImprove = memoryImproveTask.Result;
        else
            _ = memoryImproveTask.ContinueWith(task =>
            {
                if (task.IsCompletedSuccessfully) _isMemoryImprove = task.Result;
            }, TaskScheduler.Default);
    }

    private void OnSettingChanged(string key, object? value)
    {
        if (key != KeyValues.MemoryImprove) return;
        _isMemoryImprove = value is true;
        if (!_isMemoryImprove) _memoryReclaimer.Cancel();
        ApplyFrameCacheSize();
    }

    internal int DesiredFrameCacheSize => _isMemoryImprove ? MemoryImproveFrameCacheSize : DefaultFrameCacheSize;

    private void ApplyFrameCacheSize()
    {
        Frame? frame = _frame;
        if (frame is null) return;
        int desired = DesiredFrameCacheSize;
        if (frame.DispatcherQueue is { HasThreadAccess: false } queue)
        {
            queue.TryEnqueue(() =>
            {
                if (_frame is { } current && current.CacheSize != DesiredFrameCacheSize)
                    current.CacheSize = DesiredFrameCacheSize;
            });
            return;
        }
        if (frame.CacheSize != desired)
            frame.CacheSize = desired;
    }

    internal void EvictCachedPages()
    {
        if (_frame is null) return;
        // 将 CacheSize 瞬时置 0 再恢复，可驱逐 NavigationCacheMode="Enabled" 的缓存页并保留 Required 页与 BackStack。
        int desired = DesiredFrameCacheSize;
        _frame.CacheSize = 0;
        _frame.CacheSize = desired;
    }

    private void UpdateMemoryImproveReclaim(Page? pageBeforeNavigation)
    {
        NavigationCacheMode cacheMode = pageBeforeNavigation?.NavigationCacheMode ?? NavigationCacheMode.Disabled;
        if (NavigationMemoryReclaimer.ShouldSchedule(_isMemoryImprove, cacheMode))
            _ = _memoryReclaimer.Schedule();
        else
            _memoryReclaimer.Cancel();
    }

    private void RegisterFrameEvents()
    {
        if (_frame != null)
        {
            _frame.Navigated += OnNavigated;
            ApplyFrameCacheSize();
        }
    }

    private void UnregisterFrameEvents()
    {
        if (_frame != null)
        {
            _frame.Navigated -= OnNavigated;
        }
    }

    public bool GoBack()
    {
        if (CanGoBack)
        {
            if (_historyTitles.Count > 0) _historyTitles.Pop();
            Title = _historyTitles.Count > 0 ? _historyTitles.Peek() : null;
            var vmBeforeNavigation = _frame.GetPageViewModel();
            Page? pageBeforeNavigation = _frame.Content as Page;
            Type? backPageType = _frame.BackStack.LastOrDefault()?.SourcePageType;
            using IDisposable scope = EnterPageXamlScope(backPageType);
            if (_frame.Content is HomeDetailPage)
                _frame.GoBack(new SuppressNavigationTransitionInfo());
            else
                _frame.GoBack();
            if (vmBeforeNavigation is INavigationAware navigationAware)
            {
                navigationAware.OnNavigatedFrom();
            }
            UpdateMemoryImproveReclaim(pageBeforeNavigation);

            return true;
        }

        return false;
    }

    public string? Title { get; private set; }

    public bool NavigateTo(string pageKey, object? parameter = null, bool clearNavigation = false, string title = "")
    {
        Title = string.IsNullOrEmpty(title) ? null : title;
        return NavigateTo(pageKey, null, parameter, clearNavigation);
    }

    internal bool NavigateTo(string pageKey, object? parameter, bool clearNavigation, string title,
        NavigationTransitionInfo? transitionInfo)
    {
        Title = string.IsNullOrEmpty(title) ? null : title;
        return NavigateTo(pageKey, null, parameter, clearNavigation, transitionInfo);
    }

    public bool NavigateTo(Type pageType,  string title = "", object? parameter = null, bool clearNavigation = false)
    {
        Title = title;
        return NavigateTo(null, pageType, parameter, clearNavigation);
    }

    private bool NavigateTo(string? pageKey = null, Type? pageType = null, object? parameter = null,
        bool clearNavigation = false, NavigationTransitionInfo? transitionInfo = null)
    {
        if (pageKey is null && pageType is null) throw new ArgumentException("Either pageKey or pageType must be provided."); //不应该发生
        pageType ??= _pageService.GetPageType(pageKey!);
        if (_frame != null && (_frame.Content?.GetType() != pageType || (parameter != null && !parameter.Equals(_lastParameterUsed))))
        {
            _frame.Tag = clearNavigation;
            var vmBeforeNavigation = _frame.GetPageViewModel();
            Page? pageBeforeNavigation = _frame.Content as Page;
            using IDisposable scope = EnterPageXamlScope(pageType);
            var navigated = transitionInfo is not null
                ? _frame.Navigate(pageType, parameter, transitionInfo)
                : _frame.Navigate(pageType, parameter);
            if (navigated)
            {
                _historyTitles.Push(Title);
                _lastParameterUsed = parameter;
                if (vmBeforeNavigation is INavigationAware navigationAware)
                {
                    navigationAware.OnNavigatedFrom();
                }
                // 见 https://github.com/microsoft/microsoft-ui-xaml/issues/5978：延迟到转场后在后台轻量回收。
                UpdateMemoryImproveReclaim(pageBeforeNavigation);
            }
            return navigated;
        }
        if (pageKey is not null) _lastFailedNavigation = (pageKey, parameter, clearNavigation);
        return false;
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        if (sender is Frame frame)
        {
            var clearNavigation = frame.Tag is true;
            frame.Tag = false;
            if (clearNavigation)
            {
                frame.BackStack.Clear();
                _historyTitles.Clear();
            }

            _lastParameterUsed = e.Parameter;
            CrashDiagnostics.AddBreadcrumb($"Navigated to {e.SourcePageType?.FullName}");
            object? vm = frame.GetPageViewModel();
            if (vm is INavigationModeAware modeAware)
            {
                modeAware.OnNavigatedTo(e.Parameter, e.NavigationMode);
            }
            else if (vm is INavigationAware navigationAware)
            {
                navigationAware.OnNavigatedTo(e.Parameter);
            }

            Navigated?.Invoke(sender, e);
        }
    }

    private static IDisposable EnterPageXamlScope(Type? pageType)
        => pageType is null ? EmptyScope.Instance : PluginXamlHost.EnterScope(pageType.Assembly);

    private sealed class EmptyScope : IDisposable
    {
        public static readonly EmptyScope Instance = new();

        public void Dispose()
        {
        }
    }

    public void SetListDataItemForNextConnectedAnimation(object item) => Frame?.SetListDataItemForNextConnectedAnimation(item);
}
