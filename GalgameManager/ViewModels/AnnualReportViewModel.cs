using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.ViewModels;

public sealed record AnnualReportRangeOption(AnnualReportRange Range, string DisplayName);

public partial class AnnualReportViewModel(
    AnnualReportSnapshotService snapshotService,
    IGalgameCollectionService gameService,
    INavigationService navigationService,
    IInfoService infoService)
    : ObservableObject, INavigationBackHandler, INavigationModeAware, IAnnualReportPageNavigator
{
    [ObservableProperty] private Frame? _contentFrame;
    [ObservableProperty] private ICommand? _headerActionCommand;
    [ObservableProperty] private bool _hasHeaderAction;
    [ObservableProperty] private bool _isWordCloudToggleVisible;
    [ObservableProperty] private bool _isWordCloudView = true;
    [ObservableProperty] private Visibility _calculating = Visibility.Visible;
    [ObservableProperty] private Visibility _yearSelectorVisibility = Visibility.Collapsed;
    [ObservableProperty] private bool _isStatsLoading;
    [ObservableProperty] private bool _isError;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private ObservableCollection<AnnualReportRangeOption> _availableRanges = [];
    [ObservableProperty] private AnnualReportRangeOption? _selectedRange;
    [ObservableProperty] private AnnualReportSelection _selection = new();
    [ObservableProperty] private int _selectedTabIndex = -1;

    private readonly Stack<AnnualReportNavigationEntry> _backStack = new();
    private int _currentPageIndex = -1;
    private int _previousPageIndex = -1;
    private readonly AnnualReportData _annualReportData = new();
    private AnnualReportSnapshot? _snapshot;
    private AnnualReportResult? _result;
    private CancellationTokenSource? _cancellation;
    private int _generation;
    private AnnualReportRange? _loadedRange;
    private bool _isInitializing;
    private bool _isNavigated;
    private bool _isSyncingTabIndex;
    private bool _syncingWordCloudToggle;
    private Action<bool>? _wordCloudViewChanged;

    public bool CanGoBack => _backStack.Count > 0;
    public event EventHandler? CanGoBackChanged;

    public void OnNavigatedTo(object parameter) => OnNavigatedTo(parameter, NavigationMode.New);

    public void OnNavigatedTo(object parameter, NavigationMode navigationMode)
    {
        _isNavigated = true;
        if (_snapshot is not null && _currentPageIndex >= 0)
        {
            if (navigationMode != NavigationMode.Back)
                _backStack.Clear();
            _ = RefreshCurrentPageAsync();
            CanGoBackChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _backStack.Clear();
        Selection = new AnnualReportSelection();
        _currentPageIndex = -1;
        _previousPageIndex = -1;
        _loadedRange = null;
        SetSelectedTabIndex(-1);
        CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        _ = InitializeAsync();
    }

    public void OnNavigatedFrom()
    {
        _isNavigated = false;
        _cancellation?.Cancel();
        SetHeaderAction(null);
        ClearWordCloudToggle();
    }

    private async Task InitializeAsync()
    {
        Calculating = Visibility.Visible;
        IsError = false;
        ErrorMessage = string.Empty;
        try
        {
            List<AnnualReportRangeOption> orderedRanges = CaptureOrderedRanges();
            AnnualReportRangeOption targetOption = ResolveTargetRangeOption(orderedRanges, SelectedRange?.Range);

            _isInitializing = true;
            try
            {
                UpdateAvailableRanges(orderedRanges);
                SelectedRange = targetOption;
                _annualReportData.Year = ResolveDataYear(targetOption.Range, _snapshot!);
            }
            finally
            {
                _isInitializing = false;
            }

            Calculating = Visibility.Collapsed;
            NavigateToPage(0);
            await LoadRangeAsync(targetOption.Range);
        }
        catch (Exception e)
        {
            Calculating = Visibility.Collapsed;
            IsStatsLoading = false;
            IsError = true;
            ErrorMessage = e.Message;
            infoService.DeveloperEvent(e: e);
        }
    }

    private async Task RefreshCurrentPageAsync()
    {
        try
        {
            List<AnnualReportRangeOption> orderedRanges = CaptureOrderedRanges();
            AnnualReportRangeOption targetOption = ResolveTargetRangeOption(orderedRanges, SelectedRange?.Range);

            _isInitializing = true;
            try
            {
                UpdateAvailableRanges(orderedRanges);
                SelectedRange = targetOption;
                _annualReportData.Year = ResolveDataYear(targetOption.Range, _snapshot!);
            }
            finally
            {
                _isInitializing = false;
            }

            if (_currentPageIndex == 0)
                NavigateToPage(0, force: true);
            _loadedRange = null;
            await LoadRangeAsync(targetOption.Range);
        }
        catch (Exception e)
        {
            IsStatsLoading = false;
            IsError = true;
            ErrorMessage = e.Message;
            infoService.DeveloperEvent(e: e);
        }
    }

    private List<AnnualReportRangeOption> CaptureOrderedRanges()
    {
        _snapshot = snapshotService.Capture();
        Dictionary<AnnualReportRange, AnnualReportRangeOption> existing = [];
        foreach (AnnualReportRangeOption option in AvailableRanges)
            existing.TryAdd(option.Range, option);

        AnnualReportRangeOption GetOrCreate(AnnualReportRange range, string displayName) =>
            existing.TryGetValue(range, out AnnualReportRangeOption? option)
                ? option
                : new AnnualReportRangeOption(range, displayName);

        List<AnnualReportRangeOption> options =
        [
            GetOrCreate(AnnualReportRange.LastYear, "AnnualReportPage_Heatmap_RangeLastYear".GetLocalized()),
            GetOrCreate(AnnualReportRange.All, "AnnualReportPage_Range_All".GetLocalized()),
        ];
        List<int> yearOptions = AnnualReportAggregator.GetAvailableYears(_snapshot).ToList();
        if (!yearOptions.Contains(_snapshot.Today.Year))
            yearOptions.Add(_snapshot.Today.Year);
        options.AddRange(yearOptions
            .OrderByDescending(year => year)
            .Select(year => GetOrCreate(AnnualReportRange.ForYear(year),
                "AnnualReportPage_Heatmap_RangeYear".GetLocalized(year))));
        return options;
    }

    private void UpdateAvailableRanges(List<AnnualReportRangeOption> orderedRanges)
    {
        bool unchanged = AvailableRanges.Count == orderedRanges.Count &&
                         AvailableRanges.Zip(orderedRanges)
                             .All(pair => Equals(pair.First.Range, pair.Second.Range));
        if (!unchanged)
            AvailableRanges = new ObservableCollection<AnnualReportRangeOption>(orderedRanges);
    }

    private AnnualReportRangeOption ResolveTargetRangeOption(
        List<AnnualReportRangeOption> orderedRanges,
        AnnualReportRange? previousRange)
    {
        if (previousRange is not null)
        {
            AnnualReportRangeOption? existing = orderedRanges.FirstOrDefault(option => Equals(option.Range, previousRange));
            if (existing is not null) return existing;
        }
        AnnualReportRange defaultRange = AnnualReportRange.ForYear(
            AnnualReportAggregator.ResolveYear(_snapshot!));
        return orderedRanges.First(option => Equals(option.Range, defaultRange));
    }

    private static int ResolveDataYear(AnnualReportRange range, AnnualReportSnapshot snapshot) =>
        range.Kind == AnnualReportRangeKind.Year
            ? range.Year ?? snapshot.Today.Year
            : snapshot.Today.Year;

    partial void OnSelectedRangeChanged(AnnualReportRangeOption? value)
    {
        if (_isInitializing || _snapshot is null || value is null)
            return;
        _annualReportData.Year = ResolveDataYear(value.Range, _snapshot);
        if (_loadedRange is not null && Equals(_loadedRange, value.Range))
            return;
        _ = LoadRangeAsync(value.Range);
    }

    [RelayCommand]
    private Task RetryAsync()
    {
        return _snapshot is null || _currentPageIndex < 0
            ? InitializeAsync()
            : LoadRangeAsync(SelectedRange?.Range ??
                             AnnualReportRange.ForYear(AnnualReportAggregator.ResolveYear(_snapshot)));
    }

    private async Task LoadRangeAsync(AnnualReportRange range)
    {
        if (_snapshot is null || !_isNavigated)
            return;
        if (_loadedRange is not null && Equals(_loadedRange, range))
            return;

        CancellationTokenSource cancellation = new();
        CancellationTokenSource? previous = _cancellation;
        _cancellation = cancellation;
        previous?.Cancel();
        int generation = ++_generation;
        IsStatsLoading = true;
        IsError = false;
        ErrorMessage = string.Empty;

        try
        {
            AnnualReportSnapshot snapshot = _snapshot;
            _annualReportData.Year = ResolveDataYear(range, snapshot);
            AnnualReportResult result = await Task.Run(
                () => AnnualReportAggregator.Build(snapshot, range, cancellation.Token),
                cancellation.Token);
            if (!_isNavigated || generation != _generation)
                return;

            _result = result;
            _loadedRange = range;
            IsStatsLoading = false;
            if (_currentPageIndex != 0)
                NavigateToPage(_currentPageIndex, force: true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (!_isNavigated || generation != _generation)
                return;
            IsStatsLoading = false;
            IsError = true;
            ErrorMessage = e.Message;
            infoService.DeveloperEvent(e: e);
            if (_currentPageIndex != 0)
                NavigateToPage(_currentPageIndex, force: true);
        }
        finally
        {
            if (ReferenceEquals(_cancellation, cancellation))
                _cancellation = null;
            cancellation.Dispose();
        }
    }

    public void SelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        int pageIndex = sender.Items.IndexOf(sender.SelectedItem);
        if (!_isNavigated || _isSyncingTabIndex || pageIndex < 0 || pageIndex == _currentPageIndex)
            return;
        SelectTab(pageIndex);
    }

    internal void SelectTab(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex == _currentPageIndex)
            return;
        if (_currentPageIndex >= 0)
        {
            _backStack.Push(new AnnualReportNavigationEntry(_currentPageIndex, Selection));
            CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        }
        NavigateToPage(pageIndex);
    }

    public void NavigateTo(AnnualReportPage page, AnnualReportSelection? selection = null)
    {
        AnnualReportSelection resolvedSelection = selection ?? new AnnualReportSelection();
        int targetIndex = (int)page;
        if (_currentPageIndex >= 0 && (_currentPageIndex != targetIndex || Selection != resolvedSelection))
        {
            _backStack.Push(new AnnualReportNavigationEntry(_currentPageIndex, Selection));
            CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        }
        Selection = resolvedSelection;
        NavigateToPage(targetIndex, force: true);
    }

    public bool TryGoBack()
    {
        if (_backStack.Count == 0)
            return false;

        AnnualReportNavigationEntry previous = _backStack.Pop();
        Selection = previous.Selection;
        NavigateToPage(previous.PageIndex, force: true, transitionEffect: SlideNavigationTransitionEffect.FromLeft);
        CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void OpenGame(Guid gameId)
    {
        Galgame? game = gameService.GetGalgameFromUuid(gameId);
        if (game is not null)
            navigationService.NavigateTo(typeof(PlayedTimeViewModel).FullName!, game);
    }

    public void SetHeaderAction(ICommand? command)
    {
        HeaderActionCommand = command;
        HasHeaderAction = command is not null;
    }

    public void SetWordCloudToggle(bool isVisible, bool isOn, Action<bool> onChanged)
    {
        IsWordCloudToggleVisible = isVisible;
        _wordCloudViewChanged = onChanged;
        _syncingWordCloudToggle = true;
        IsWordCloudView = isOn;
        _syncingWordCloudToggle = false;
    }

    public void ClearWordCloudToggle()
    {
        IsWordCloudToggleVisible = false;
        _wordCloudViewChanged = null;
    }

    partial void OnIsWordCloudViewChanged(bool value)
    {
        if (!_syncingWordCloudToggle)
            _wordCloudViewChanged?.Invoke(value);
    }

    private void NavigateToPage(int pageIndex, bool force = false, SlideNavigationTransitionEffect? transitionEffect = null)
    {
        int normalizedIndex = pageIndex is >= 0 and <= 7 ? pageIndex : 0;
        if (!force && _currentPageIndex == normalizedIndex)
            return;

        SetHeaderAction(null);
        ClearWordCloudToggle();
        Type pageType = normalizedIndex switch
        {
            0 => typeof(Views.AnnualReportSubPageHeatmap),
            1 => typeof(Views.AnnualReportOverviewPage),
            2 => typeof(Views.AnnualReportRhythmPage),
            3 => typeof(Views.AnnualReportWorksPage),
            4 => typeof(Views.AnnualReportTastePage),
            5 => typeof(Views.AnnualReportProductionPage),
            6 => typeof(Views.AnnualReportCollectionPage),
            7 => typeof(Views.AnnualReportEvaluationPage),
            _ => typeof(Views.AnnualReportSubPageHeatmap)
        };

        _previousPageIndex = _currentPageIndex;
        _currentPageIndex = normalizedIndex;
        SetSelectedTabIndex(normalizedIndex);
        YearSelectorVisibility = normalizedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (ContentFrame is null)
            return;

        object parameter = normalizedIndex == 0
            ? _annualReportData
            : new AnnualReportPageContext(
                _result,
                IsStatsLoading,
                IsError ? ErrorMessage : null,
                Selection,
                this);

        NavigationTransitionInfo transition = transitionEffect is null && normalizedIndex == _previousPageIndex
            ? new SuppressNavigationTransitionInfo()
            : new SlideNavigationTransitionInfo
            {
                Effect = transitionEffect ?? (normalizedIndex - _previousPageIndex > 0
                    ? SlideNavigationTransitionEffect.FromRight
                    : SlideNavigationTransitionEffect.FromLeft)
            };
        ContentFrame.Navigate(pageType, parameter, transition);
    }

    private void SetSelectedTabIndex(int index)
    {
        _isSyncingTabIndex = true;
        try
        {
            SelectedTabIndex = index;
        }
        finally
        {
            _isSyncingTabIndex = false;
        }
    }

    private sealed record AnnualReportNavigationEntry(int PageIndex, AnnualReportSelection Selection);
}

/// <summary>
/// 存放年度报告数据
/// </summary>
public partial class AnnualReportData : ObservableObject
{
    public static readonly int[] PlayedTimeRange = [0, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60];

    /// <summary>
    /// 本次报告统计的年份，由<see cref="Helpers.AnnualReportAggregator.ResolveYear"/>决定：
    /// 优先当前年份，当前年份没有任何游玩记录时回退到最近一个有记录的年份
    /// </summary>
    public int Year { get; set; } = DateTime.Now.Year;

    /// 今年是否有游玩记录，供各分页做空态展示
    public bool HasPlayData => TotalGamesPlayed > 0;

    /// 是否统计出了连续游玩期间的主要游戏，供空态展示
    public bool HasStreakGame => LongestStreakGameTime > 0;

    [ObservableProperty] private Galgame _favoriteGame = new();
    [ObservableProperty] private double _favoriteGamePlayedTime; //最喜欢的游戏的时间，小时
    [ObservableProperty] private double _playedTime; //玩过的总时间，小时
    /// 每个月的玩过的时间，小时
    public double[] PlayedTimePerMonth = new double[12];
    /// 每个月玩过的游戏数
    public int[] PlayedGamesPerMonth = new int[12];
    /// 玩过的游戏数
    public int TotalGamesPlayed;
    /// 每个游戏时长区间的游戏数，只统计本年度玩过的游戏。下标表示从PlayedTimeRange[i]到PlayedTimeRange[i+1]的区间，
    /// 若i是最后一个元素，则表示PlayedTimeRange[i]+的区间
    public int[] PlayedTimeRangeCnt = new int[PlayedTimeRange.Length];
    public Dictionary<PlayType, int> PlayTypeCnt = new(); //玩过的游戏状态统计
    [ObservableProperty] private Category _favouriteDeveloper = new(); //最喜欢的开发商
    public List<Galgame> GamesInFavouriteDeveloper = new(); //今年玩过的最喜欢的开发商的游戏
    public int LongestStreak; //最长连续游玩天数
    public Galgame LongestStreakGame = new(); //最长连续游玩期间主要玩的游戏
    public double LongestStreakGameTime; //最长连续游玩期间主要玩的游戏的时长
    public double[] PlayTimePerDayOfWeek = new double[7]; //周一到周日的游玩时长，注意数组下标0表示周日
    public int NewGamesCount; //年度入库统计
    public double AverageRating; //年度评分概览
    public int CommentWordCount; //吐槽字数统计
    public Galgame?[] MonthlyBestGames = new Galgame?[12]; //月度之星
}
