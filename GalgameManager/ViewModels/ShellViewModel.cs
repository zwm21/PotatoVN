using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Views;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    [ObservableProperty] private bool _isBackEnabled;
    [ObservableProperty] private object? _selected;
    [ObservableProperty] private bool _isDeveloperMode;
    private int _unreadInfos;
    private readonly IBgTaskService _bgTaskService;
    private readonly IInfoService _infoService;
    private string? _forcedTitle;
    [ObservableProperty] private string? _title;
    [ObservableProperty] private bool _infoPageBadgeVisibility;
    [ObservableProperty] private int _infoPageBadgeCount;
    [ObservableProperty] private string _playingStatusText = string.Empty;
    [ObservableProperty] private Visibility _playingStatusVisibility = Visibility.Collapsed;
    [ObservableProperty] private bool _showPageSubtitle = true;

    private static readonly HashSet<Type> HiddenSubtitlePages =
    [
        typeof(GalgameManager.Views.MultiStreamPage),
        typeof(HomePage),
        typeof(HomeDetailPage),
        typeof(LibraryPage),
        typeof(CategoryPage),
        typeof(CharactersPage),
        typeof(AnnualReportPage),
        typeof(InfoPage),
        typeof(AccountPage),
        typeof(PluginPage),
        typeof(ConsolePage),
        typeof(SettingsPage),
    ];

    internal static bool ShouldShowPageSubtitle(Type? pageType) =>
        pageType is null || !HiddenSubtitlePages.Contains(pageType);

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _playingStatusTimer;
    private Galgame? _playingGame;

    public string? SelectedPageTitle
    {
        get
        {
            if (_forcedTitle != null) return _forcedTitle;
            if (Selected is NavigationViewItem navigationViewItem)
            {
                // 导航项的 Content 是一个 Grid
                if (navigationViewItem.Content is Grid grid)
                {
                    // 找到 Grid 中的 TextBlock
                    foreach (var child in grid.Children)
                    {
                        if (child is TextBlock textBlock)
                        {
                            return textBlock.Text;
                        }
                    }
                }
                // 对于隐藏的导航项，可能没有使用 Grid 结构
                else if (navigationViewItem.Content is string text)
                {
                    return text;
                }
            }
            return null;
        }
    }


    public INavigationService NavigationService
    {
        get;
    }

    public INavigationViewService NavigationViewService
    {
        get;
    }

    public ShellViewModel(INavigationService navigationService, INavigationViewService navigationViewService,
        IBgTaskService bgTaskService, ILocalSettingsService localSettingsService,
        IInfoService infoService)
    {
        NavigationService = navigationService;
        NavigationViewService = navigationViewService;
        _bgTaskService = bgTaskService;
        _infoService = infoService;

        _isDeveloperMode = localSettingsService.ReadSettingAsync<bool>(KeyValues.DevelopmentMode).Result;

        NavigationService.Navigated += OnNavigated;
        NavigationViewService.CanGoBackChanged += OnCanGoBackChanged;
        _bgTaskService.BgTaskAdded += OnBgTaskAdded;
        _bgTaskService.BgTaskRemoved += OnBgTaskRemoved;
        infoService.Infos.CollectionChanged += (_, _) =>
        {
            if(_isDeveloperMode == false) return;
            _unreadInfos = infoService.Infos.Count(info =>
                info.Severity is InfoBarSeverity.Warning or InfoBarSeverity.Error && info.Read == false);
            UpdateInfoPageBadge();
        };
        localSettingsService.OnSettingChanged += HandleLocalSettingChanged;
        infoService.OnInfo += (severity, title, msg, displayTime) =>
            _ = DisplayInfoMsgAsync(severity, title, msg, displayTime);
        infoService.OnEvent += (severity, title, msg, callbackAction, callbackButtonText) =>
            _ = DisplayEventMsgAsync(severity, title, msg, callbackAction: callbackAction, callbackButtonText: callbackButtonText);

        UpdateInfoPageBadge();
    }

    public bool GoBack() => NavigationViewService.GoBack();

    private bool _playingStatusTrackingActive;

    private void OnBgTaskAdded(BgTaskBase task)
    {
        UpdateInfoPageBadge();
        if (task is RecordPlayTimeTask && _playingStatusTrackingActive)
            UiThreadInvokeHelper.Invoke(EnsurePlayingStatusTimerMatchesTasks);
    }

    private void OnBgTaskRemoved(BgTaskBase task)
    {
        UpdateInfoPageBadge();
        if (task is RecordPlayTimeTask)
            UiThreadInvokeHelper.Invoke(EnsurePlayingStatusTimerMatchesTasks);
    }

    public void StartPlayingStatusTimer()
    {
        _playingStatusTrackingActive = true;
        EnsurePlayingStatusTimerMatchesTasks();
    }

    public void StopPlayingStatusTimer()
    {
        _playingStatusTrackingActive = false;
        StopPlayingStatusTimerCore();
    }

    private void EnsurePlayingStatusTimerMatchesTasks()
    {
        RefreshPlayingStatus();
        if (!_playingStatusTrackingActive || !HasActiveRecordPlayTimeTask())
        {
            StopPlayingStatusTimerCore();
            return;
        }
        if (_playingStatusTimer is not null) return;
        Microsoft.UI.Dispatching.DispatcherQueue? queue;
        try
        {
            queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        }
        catch (Exception)
        {
            return;
        }
        if (queue is null) return;

        Microsoft.UI.Dispatching.DispatcherQueueTimer timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.IsRepeating = true;
        timer.Tick += OnPlayingStatusTick;
        timer.Start();
        _playingStatusTimer = timer;
    }

    private void StopPlayingStatusTimerCore()
    {
        if (_playingStatusTimer is null) return;
        _playingStatusTimer.Tick -= OnPlayingStatusTick;
        _playingStatusTimer.Stop();
        _playingStatusTimer = null;
    }

    private bool HasActiveRecordPlayTimeTask()
    {
        foreach (BgTaskBase task in _bgTaskService.GetBgTasks())
            if (task is RecordPlayTimeTask)
                return true;
        return false;
    }

    private void OnPlayingStatusTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        try
        {
            RefreshPlayingStatus();
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    private void RefreshPlayingStatus()
    {
        Galgame? game = null;
        TrackingSnapshot? snapshot = null;
        foreach (BgTaskBase task in _bgTaskService.GetBgTasks())
        {
            if (task is not RecordPlayTimeTask { IsTracking: true } playTimeTask) continue;
            if (playTimeTask.Galgame is null) continue;
            game = playTimeTask.Galgame;
            snapshot = playTimeTask.GetTrackingSnapshot();
            break;
        }

        if (game is null || snapshot is null)
        {
            _playingGame = null;
            PlayingStatusText = string.Empty;
            PlayingStatusVisibility = Visibility.Collapsed;
            return;
        }

        _playingGame = game;
        string name = string.IsNullOrWhiteSpace(snapshot.GameName)
            ? game.Name.Value ?? string.Empty
            : snapshot.GameName;
        string wallClock = FormatWallClock(snapshot.WallClock);
        PlayingStatusText = string.IsNullOrWhiteSpace(name) ? wallClock : name + " " + wallClock;
        PlayingStatusVisibility = Visibility.Visible;
    }

    private static string FormatWallClock(TimeSpan wallClock) =>
        wallClock.TotalHours >= 1
            ? $"{(int)wallClock.TotalHours:00}:{wallClock.Minutes:00}:{wallClock.Seconds:00}"
            : $"{wallClock.Minutes:00}:{wallClock.Seconds:00}";

    [RelayCommand]
    private void OpenPlayingGame()
    {
        if (_playingGame is null) return;
        NavigationHelper.NavigateToGalgamePage(NavigationService,
            new GalgamePageParameter { Galgame = _playingGame });
    }

    private void OnCanGoBackChanged(object? sender, EventArgs e)
    {
        IsBackEnabled = NavigationViewService.CanGoBack;
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        IsBackEnabled = NavigationViewService.CanGoBack;
        _forcedTitle = NavigationService.Title;
        var selectedItem = NavigationViewService.GetSelectedItem(e.SourcePageType);
        if (selectedItem != null) Selected = selectedItem;
        ShowPageSubtitle = ShouldShowPageSubtitle(e.SourcePageType);
        OnPropertyChanged(nameof(SelectedPageTitle));

        IsInfoBarOpen = false;
    }

    private void HandleLocalSettingChanged(string key, object? value)
    {
        if (key == KeyValues.DevelopmentMode)
            IsDeveloperMode = value as bool? ?? false;
    }

    private void UpdateInfoPageBadge()
    {
        InfoPageBadgeCount = _bgTaskService.GetBgTasks().Count() + _unreadInfos;
        InfoPageBadgeVisibility = InfoPageBadgeCount > 0;
    }

    #region INFO_BAR_CTRL

    private int _infoBarIndex;
    [ObservableProperty] private bool _isInfoBarOpen;
    [ObservableProperty] private string? _infoBarTitle;
    [ObservableProperty] private string? _infoBarMessage;
    [ObservableProperty] private InfoBarSeverity _infoBarSeverity = InfoBarSeverity.Informational;
    public ObservableCollection<ShellEventViewModel> ShellEvents { get; } = new();

    private async Task DisplayInfoMsgAsync(InfoBarSeverity infoBarSeverity, string? title, string? msg,
        int delayMs = 3000)
    {
        if (title is null && msg is null)
        {
            IsInfoBarOpen = false;
            return;
        }

        var currentIndex = ++_infoBarIndex;
        InfoBarSeverity = infoBarSeverity;
        InfoBarTitle = title;
        InfoBarMessage = msg;
        IsInfoBarOpen = true;
        await Task.Delay(delayMs);
        if (currentIndex == _infoBarIndex)
            IsInfoBarOpen = false;
    }

    private async Task DisplayEventMsgAsync(InfoBarSeverity infoBarSeverity, string? title, string? msg,
        int delayMs = 3000, Action? callbackAction = null, string? callbackButtonText = null)
    {
        if (msg?.Length >= 200)
        {
            msg = msg[..200];
            if (msg.Count(c => c == '\n') > 1)
            {
                msg = string.Join('\n', msg.Split('\n').Take(2));
                msg = msg[..^4];
            }
            msg += "...";
        }

        while (ShellEvents.Count >= 3) ShellEvents.RemoveAt(0); // 最多同时显示3个事件
        ShellEventViewModel? shellEvent = null;
        shellEvent = new ShellEventViewModel
        {
            Title = title,
            Message = msg,
            Severity = infoBarSeverity,
            CallbackAction = callbackAction ?? NavigateToInfoPage,
            CallbackButtonText = callbackButtonText ?? "ShellPage_Info_Event".GetLocalized(),
            DismissAction = () =>
            {
                if (shellEvent is not null)
                    ShellEvents.Remove(shellEvent);
            },
        };
        ShellEvents.Add(shellEvent);
        await Task.Delay(delayMs);
        ShellEvents.Remove(shellEvent);
    }

    [RelayCommand]
    private void DismissInfoBar() => IsInfoBarOpen = false;

    [RelayCommand]
    private void NavigateToInfoPage()
    {
        NavigationService.NavigateTo(typeof(InfoViewModel).FullName!);
    }

    #endregion
}

public partial class ShellEventViewModel
{
    public string? Title;
    public string? Message;
    public InfoBarSeverity Severity;
    public Action? CallbackAction { get; init; }
    public string? CallbackButtonText { get; init; }
    public Action? DismissAction { get; init; }

    [RelayCommand]
    private void ExecuteCallback()
    {
        CallbackAction?.Invoke();
        DismissAction?.Invoke();
    }

    [RelayCommand]
    private void Dismiss() => DismissAction?.Invoke();
}
