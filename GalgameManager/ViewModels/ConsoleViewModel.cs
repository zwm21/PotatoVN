using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog.Events;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

namespace GalgameManager.ViewModels;

/// <summary>
/// 控制台页 ViewModel：实时日志流 + Mini CLI。<br/>
/// 设计上的两条红线：<br/>
/// 1. <b>零后台轮询</b>：<see cref="_refreshTimer"/> 只在 <see cref="OnNavigatedTo"/> 启动、
///    <see cref="OnNavigatedFrom"/> 停止。Frame 会缓存页面实例，离开页签后若不停表，
///    每个已访问过的控制台页都会各自跑一个 250ms 定时器。<br/>
/// 2. <b>UI 线程读写快照</b>：<see cref="RecordPlayTimeTask.GetTrackingSnapshot"/> 约定必须
///    在 UI 线程调用，因此定时器用 <see cref="DispatcherQueueTimer"/> 而非后台定时器。
/// </summary>
public partial class ConsoleViewModel : ObservableObject, INavigationAware
{
    /// <summary>增量刷新节拍。250ms 足够顺眼，又不至于把 UI 线程的这点活儿摊太碎。</summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);

    private const int KeywordDebounceMs = 150;

    private readonly InMemoryLogSink _logSink;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IGalgameCollectionService _galgameCollectionService;
    private readonly IBgTaskService _bgTaskService;
    private readonly IInfoService _infoService;
    private readonly IPluginService _pluginService;
    private readonly IStaffService _staffService;

    /// <summary>同一时间只允许一个异步命令在跑，避免重复回车造成回显交错。</summary>
    private bool _asyncCommandRunning;

    // 用全限定名而不是只 using Microsoft.UI.Dispatching：Windows.System 里也有一个
    // DispatcherQueueTimer（且 Windows.System 还得留着给 Launcher 用），两个都导入会 CS0104。
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _refreshTimer;

    /// <summary>已同步到界面的最大序号；0 表示尚未同步过任何条目。</summary>
    private long _lastSequenceId;

    /// <summary>级别统计已处理到的序号。</summary>
    private long _statsSequenceId;
    private ConsoleLevelCounts _levelCounts;
    private readonly Queue<ConsoleLogEntry> _countedQueue = new();

    /// <summary>暂停期间积压的新条目；恢复时一次性补齐。</summary>
    private readonly List<ConsoleLogEntry> _pausedBacklog = [];
    private long _pausedBacklogStartSequence;

    private CancellationTokenSource? _keywordDebounceCts;

    /// <summary>命令历史与当前翻页游标；<c>-1</c> 表示正在编辑新行。</summary>
    private readonly List<string> _commandHistory = [];
    private int _historyCursor = -1;

    /// <summary>按 Up/Down 翻历史时暂存用户正在编辑的那半行，翻回来时要还原。</summary>
    private string _draftInput = string.Empty;

    private readonly BatchObservableCollection<ConsoleListItem> _entries = new();
    public ObservableCollection<ConsoleListItem> Entries => _entries;

    /// <summary>正在追踪的游戏，每个占控制台追踪区的一行；空集合时整块容器隐藏。</summary>
    public ObservableCollection<ConsoleTrackingItem> ActiveTrackings { get; } = [];

    [ObservableProperty] private LogEventLevel? _minLevel;
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private bool _autoScroll = true;
    [ObservableProperty] private bool _compactDuplicates = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseButtonText))]
    [NotifyPropertyChangedFor(nameof(PausedStatusVisibility))]
    private bool _isPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PausedBacklogText))]
    private int _pausedBacklogCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScrollToBottomVisibility))]
    private bool _isUserScrolledAway;

    [ObservableProperty] private string _displayedCountText = string.Empty;

    public string PauseButtonText => IsPaused
        ? "ConsolePage_Resume".GetLocalized()
        : "ConsolePage_Pause".GetLocalized();

    public Visibility PausedStatusVisibility => IsPaused ? Visibility.Visible : Visibility.Collapsed;

    public string PausedBacklogText => "ConsolePage_PausedBacklog".GetLocalized(PausedBacklogCount);

    public Visibility ScrollToBottomVisibility =>
        IsUserScrolledAway ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>追踪区容器显隐；无活跃任务时为 <see cref="Visibility.Collapsed"/>。</summary>
    [ObservableProperty] private Visibility _trackingBarVisibility = Visibility.Collapsed;

    [ObservableProperty] private string _commandInput = string.Empty;

    /// <summary>
    /// 级别下拉当前选中的项。<br/>
    /// <b>不能直接把 <see cref="LogEventLevel?""/> 当 ItemsSource</b>：WinUI 的 ComboBox
    /// 把 <c>null</c> 当成「未选中」而不渲染内容，于是「全部」那一项显示成空白，
    /// 用户看不出当前筛的是哪个级别。包一层非空选项对象即可绕开。
    /// </summary>
    [ObservableProperty] private ConsoleLevelOption _selectedLevelOption;

    /// <summary>
    /// 级别下拉的 5 个候选项，首项是「全部」（<c>Level == null</c>）。<br/>
    /// 文案在构造时取本地化——这些项是代码里 new 出来的，没有可挂 <c>x:Uid</c> 的具名元素。
    /// </summary>
    public IReadOnlyList<ConsoleLevelOption> LevelOptions { get; }

    public ConsoleViewModel(InMemoryLogSink logSink, ILocalSettingsService localSettingsService,
        IGalgameCollectionService galgameCollectionService, IBgTaskService bgTaskService,
        IInfoService infoService, IPluginService pluginService, IStaffService staffService)
    {
        _logSink = logSink;
        _localSettingsService = localSettingsService;
        _galgameCollectionService = galgameCollectionService;
        _bgTaskService = bgTaskService;
        _infoService = infoService;
        _pluginService = pluginService;
        _staffService = staffService;
        LevelOptions =
        [
            new(null, "ConsolePage_MinLevel_All".GetLocalized(), level => MinLevel = level),
            new(LogEventLevel.Debug, "ConsolePage_MinLevel_Debug".GetLocalized(), level => MinLevel = level),
            new(LogEventLevel.Information, "ConsolePage_MinLevel_Information".GetLocalized(), level => MinLevel = level),
            new(LogEventLevel.Warning, "ConsolePage_MinLevel_Warning".GetLocalized(), level => MinLevel = level),
            new(LogEventLevel.Error, "ConsolePage_MinLevel_Error".GetLocalized(), level => MinLevel = level),
        ];
        _selectedLevelOption = LevelOptions[0];
        _selectedLevelOption.IsSelected = true;
        UpdateLevelCountsUi();
        UpdateDisplayedCountText();
    }

    public void OnNavigatedTo(object parameter)
    {
        // 首次进来或上次离开后又积累了一批日志：全量重建一次，避免只有增量造成空洞。
        RebuildAll();
        // 追踪条不能等第一个 250ms 节拍：游戏运行中切进控制台页时，那 250ms 里
        // 用户看到的是「没有追踪条」，会以为追踪断了。首帧立刻刷一次。
        UpdateTrackingBar();
        StartTimer();
    }

    public void OnNavigatedFrom()
    {
        CancelKeywordDebounce();
        StopTimer();
    }

    #region 定时器生命周期

    /// <summary>
    /// 创建并启动刷新定时器。<br/>
    /// <b>必须显式调用 <see cref="Microsoft.UI.Dispatching.DispatcherQueueTimer.Start"/></b>：
    /// <c>DispatcherQueue.CreateTimer()</c> 返回的定时器默认处于停止态，
    /// <see cref="Microsoft.UI.Dispatching.DispatcherQueueTimer.IsRunning"/> 是只读属性
    /// （没有 setter，编译期就无法用 <c>IsRunning = true</c> 启动），
    /// 而只设 <see cref="Microsoft.UI.Dispatching.DispatcherQueueTimer.Interval"/> 并不会让它跑起来。<br/>
    /// 幂等：已有定时器或当前线程没有 DispatcherQueue 时直接返回，重复调用不会创建第二个定时器。
    /// </summary>
    public void StartTimer()
    {
        if (_refreshTimer is not null) return;
        Microsoft.UI.Dispatching.DispatcherQueue? dispatcherQueue;
        try
        {
            dispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        }
        catch (Exception)
        {
            // 无 WinUI 上下文（例如单元测试）时没有定时器可创建。
            return;
        }
        if (dispatcherQueue is null) return;

        Microsoft.UI.Dispatching.DispatcherQueueTimer timer = dispatcherQueue.CreateTimer();
        timer.Interval = RefreshInterval;
        timer.IsRepeating = true;
        timer.Tick += OnRefreshTick;
        timer.Start();
        _refreshTimer = timer;
    }

    /// <summary>
    /// 停止并释放刷新定时器。<b>public 且幂等</b>：除了 <see cref="OnNavigatedFrom"/>，
    /// <c>ConsolePage</c> 的 <c>Unloaded</c> 也会调它——那条路径覆盖窗口内容被卸载、
    /// 父容器被移除等不经 Frame 导航回调的场景。<br/>
    /// 必须先解绑 <see cref="OnRefreshTick"/> 再 <c>Stop()</c>：定时器对象在停止后仍可能被
    /// DispatcherQueue 持有一小会儿，若还挂着事件，那一小段时间里 Tick 仍会进来，
    /// 而此时 <see cref="_refreshTimer"/> 已被置 null，重入 <see cref="StartTimer"/> 会造出第二个定时器。<br/>
    /// 重复调用、或与 <see cref="OnNavigatedFrom"/> 连续调用都安全（null 检查 + 解绑幂等）。
    /// </summary>
    public void StopTimer()
    {
        if (_refreshTimer is null) return;
        _refreshTimer.Tick -= OnRefreshTick;
        _refreshTimer.Stop();
        _refreshTimer = null;
    }

    private void OnRefreshTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        try
        {
            SyncIncremental();
            UpdateTrackingBar();
        }
        catch (Exception e)
        {
            // 定时器回调抛异常会直接被 UI 框架吞掉且不带任何痕迹，这里必须自己接住。
            _infoService.DeveloperEvent(e: e);
        }
    }

    #endregion

    #region 筛选条件变化

    partial void OnMinLevelChanged(LogEventLevel? value)
    {
        SyncSelectedLevelOption(value);
        RebuildAll();
    }

    partial void OnKeywordChanged(string value) => ScheduleKeywordRebuild();

    partial void OnCompactDuplicatesChanged(bool value) => RebuildAll();

    partial void OnAutoScrollChanged(bool value)
    {
        if (!value) return;
        IsUserScrolledAway = false;
        ScrollToEndIfNeeded();
    }

    private void ScheduleKeywordRebuild()
    {
        CancelKeywordDebounce();
        CancellationTokenSource cts = new();
        _keywordDebounceCts = cts;
        _ = DebounceKeywordRebuildAsync(cts);
    }

    private void CancelKeywordDebounce()
    {
        CancellationTokenSource? cts = _keywordDebounceCts;
        _keywordDebounceCts = null;
        if (cts is null) return;
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 任务已经结束并释放；无需再取消。
        }
    }

    private async Task DebounceKeywordRebuildAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(KeywordDebounceMs, cts.Token);
            if (cts.IsCancellationRequested) return;
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
            {
                if (!cts.IsCancellationRequested) RebuildAll();
            });
        }
        catch (OperationCanceledException)
        {
            // 被更新的击键取代。
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
        finally
        {
            if (ReferenceEquals(_keywordDebounceCts, cts))
                _keywordDebounceCts = null;
            cts.Dispose();
        }
    }

    /// <summary>测试/显式刷新用：跳过 150ms 防抖立即按当前关键词重建。</summary>
    internal void FlushKeywordDebounce()
    {
        CancelKeywordDebounce();
        RebuildAll();
    }

    /// <summary>
    /// 下拉选中项变化时同步到 <see cref="MinLevel"/>。<br/>
    /// <see cref="MinLevel"/> 是真正的筛选条件，<see cref="SelectedLevelOption"/> 只是它的
    /// UI 包装——ComboBox 绑后者、筛选器读前者。分开是因为 ComboBox 需要能显示文案的选项对象，
    /// 而筛选器需要 <see cref="LogEventLevel?"/>。
    /// </summary>
    partial void OnSelectedLevelOptionChanged(ConsoleLevelOption value)
    {
        if (value is null) return;
        MinLevel = value.Level;
    }

    private void SyncSelectedLevelOption(LogEventLevel? level)
    {
        for (var i = 0; i < LevelOptions.Count; i++)
        {
            ConsoleLevelOption option = LevelOptions[i];
            option.IsSelected = option.Level == level;
            if (option.Level == level && !ReferenceEquals(SelectedLevelOption, option))
                SelectedLevelOption = option;
        }
    }

    /// <summary>
    /// 从 <see cref="InMemoryLogSink.Snapshot"/> 过一遍筛选器全量重建界面列表。<br/>
    /// 使用 <see cref="BatchObservableCollection{T}.ReplaceAll"/> 只发一次 Reset 通知，
    /// 避免 2,000 条日志逐条 Add 造成的高频重排与闪烁；暂停时排除积压条目。<br/>
    /// <see cref="_lastSequenceId"/> 必须跟着重置成当前最新序号，否则紧接着的增量同步
    /// 会把刚重建出来的条目再追加一遍。
    /// </summary>
    private void RebuildAll()
    {
        IReadOnlyList<ConsoleLogEntry> snapshot = _logSink.Snapshot();
        ResetStatsFrom(snapshot);
        if (IsPaused)
        {
            _pausedBacklog.Clear();
            for (var i = 0; i < snapshot.Count; i++)
                if (snapshot[i].Sequence > _pausedBacklogStartSequence)
                    _pausedBacklog.Add(snapshot[i]);
            while (_pausedBacklog.Count > _logSink.Capacity) _pausedBacklog.RemoveAt(0);
            PausedBacklogCount = _pausedBacklog.Count;
        }

        IReadOnlyList<ConsoleLogEntry> visible = IsPaused
            ? snapshot.Where(e => e.Sequence <= _pausedBacklogStartSequence).ToList()
            : snapshot;
        List<ConsoleLogEntry> filtered = ConsoleLogFilter.Filter(visible, MinLevel, Keyword);
        List<ConsoleListItem> items = BuildListItems(filtered);
        _entries.ReplaceAll(items);
        _lastSequenceId = _logSink.LatestSequenceId;
        if (Entries.Count == 0) IsUserScrolledAway = false;
        UpdateDisplayedCountText();
        ScrollToEndIfNeeded();
    }

    private List<ConsoleListItem> BuildListItems(IReadOnlyList<ConsoleLogEntry> filtered)
    {
        List<ConsoleListItem> items = [];
        if (!CompactDuplicates)
        {
            for (var i = 0; i < filtered.Count; i++) items.Add(ConsoleListItem.Create(filtered[i]));
            return items;
        }
        List<ConsoleLogGroup> groups = ConsoleLogCompactor.Compact(filtered);
        for (var i = 0; i < groups.Count; i++)
            items.Add(ConsoleListItem.Create(groups[i].Entry, groups[i].Count));
        return items;
    }

    private void ResetStatsFrom(IReadOnlyList<ConsoleLogEntry> snapshot)
    {
        _levelCounts = ConsoleLogStats.Count(snapshot);
        _countedQueue.Clear();
        for (var i = 0; i < snapshot.Count; i++) _countedQueue.Enqueue(snapshot[i]);
        _statsSequenceId = _logSink.LatestSequenceId;
        UpdateLevelCountsUi();
    }

    private void SyncStats()
    {
        long latest = _logSink.LatestSequenceId;
        if (latest < _statsSequenceId)
        {
            ResetStatsFrom(_logSink.Snapshot());
            return;
        }
        if (latest == _statsSequenceId) return;
        long expected = latest - _statsSequenceId;
        IReadOnlyList<ConsoleLogEntry> delta = _logSink.GetEntriesSince(_statsSequenceId);
        if (delta.Count != expected)
        {
            ResetStatsFrom(_logSink.Snapshot());
            return;
        }
        for (var i = 0; i < delta.Count; i++)
        {
            ConsoleLogStats.Add(ref _levelCounts, delta[i]);
            _countedQueue.Enqueue(delta[i]);
        }
        while (_countedQueue.Count > _logSink.Capacity)
            ConsoleLogStats.Subtract(ref _levelCounts, _countedQueue.Dequeue());
        _statsSequenceId = latest;
        UpdateLevelCountsUi();
    }

    private void UpdateLevelCountsUi()
    {
        for (var i = 0; i < LevelOptions.Count; i++)
        {
            ConsoleLevelOption option = LevelOptions[i];
            option.Count = option.Level switch
            {
                null => _levelCounts.Total,
                LogEventLevel.Debug or LogEventLevel.Verbose => _levelCounts.Debug,
                LogEventLevel.Information => _levelCounts.Info,
                LogEventLevel.Warning => _levelCounts.Warning,
                LogEventLevel.Error or LogEventLevel.Fatal => _levelCounts.Error,
                _ => 0,
            };
        }
    }

    private void UpdateDisplayedCountText() =>
        DisplayedCountText = "ConsolePage_Status_Shown".GetLocalized(Entries.Count);

    /// <summary>
    /// 增量同步：只把 <see cref="_lastSequenceId"/> 之后的新条目里匹配筛选条件的追加进界面。<br/>
    /// 暂停时新条目进入积压缓冲而不改 UI；恢复时一次性重建补齐。
    /// </summary>
    private void SyncIncremental()
    {
        SyncStats();
        long latest = _logSink.LatestSequenceId;
        if (latest < _lastSequenceId)
        {
            RebuildAll();
            return;
        }
        if (latest == _lastSequenceId) return;

        IReadOnlyList<ConsoleLogEntry> delta = _logSink.GetEntriesSince(_lastSequenceId);
        if (IsPaused)
        {
            for (var i = 0; i < delta.Count; i++) _pausedBacklog.Add(delta[i]);
            while (_pausedBacklog.Count > _logSink.Capacity) _pausedBacklog.RemoveAt(0);
            _lastSequenceId = latest;
            PausedBacklogCount = _pausedBacklog.Count;
            return;
        }

        var added = 0;
        for (var i = 0; i < delta.Count; i++)
        {
            ConsoleLogEntry entry = delta[i];
            if (!ConsoleLogFilter.Matches(entry, MinLevel, Keyword)) continue;
            if (CompactDuplicates && _entries.Count > 0 && ConsoleLogCompactor.CanFold(_entries[^1].Entry, entry))
            {
                _entries[^1].IncrementRepeat(entry);
            }
            else
            {
                _entries.Add(ConsoleListItem.Create(entry));
            }
            added++;
        }
        _lastSequenceId = latest;

        if (added == 0)
        {
            UpdateDisplayedCountText();
            return;
        }

        // 界面集合与 sink 同步封顶：sink 是环形缓冲，满了会把最旧的挤掉，
        // 界面这边不同步裁剪就会无限增长，把 ListView 的虚拟化优势整个吃掉。
        while (Entries.Count > _logSink.Capacity)
            _entries.RemoveAt(0);

        UpdateDisplayedCountText();
        ScrollToEndIfNeeded();
    }

    #endregion

    #region 追踪条

    /// <summary>
    /// 刷新「游戏运行中」追踪区。<br/>
    /// <b>每个正在追踪的游戏各占一行</b>：<c>BgTaskService._bgTasks</c> 是普通 <c>List</c>，
    /// 去重键只是游戏 UUID（见 <c>GameLaunchService.AddPlayTimeTaskAsync</c>），
    /// 同时启动不同游戏时多个 <see cref="RecordPlayTimeTask"/> 会并存，
    /// 只显示第一个会让用户以为另一款没在计时。<br/>
    /// 行数不变时原地更新各属性，不清空重建集合——每 250ms 全量 Clear + Add 会让
    /// ItemsControl 重新实例化每一行，肉眼可见地闪。<br/>
    /// <b>必须在 UI 线程调用</b>（<see cref="RecordPlayTimeTask.GetTrackingSnapshot"/> 的约定）。
    /// </summary>
    private void UpdateTrackingBar()
    {
        List<RecordPlayTimeTask> tracking = [];
        foreach (BgTaskBase task in _bgTaskService.GetBgTasks())
        {
            if (task is not RecordPlayTimeTask playTimeTask) continue;
            if (!playTimeTask.IsTracking) continue;
            tracking.Add(playTimeTask);
        }

        if (tracking.Count == 0)
        {
            TrackingBarVisibility = Visibility.Collapsed;
            _displayedTasks.Clear();
            ActiveTrackings.Clear();
            return;
        }

        TrackingBarVisibility = Visibility.Visible;

        // 行对应的任务集合变了（开了新游戏 / 关了一款 / 顺序变了）才动集合结构
        if (_displayedTasks.Count != tracking.Count || !_displayedTasks.SequenceEqual(tracking))
        {
            _displayedTasks.Clear();
            _displayedTasks.AddRange(tracking);
            ActiveTrackings.Clear();
            for (var i = 0; i < tracking.Count; i++)
                ActiveTrackings.Add(new ConsoleTrackingItem());
        }

        for (var i = 0; i < tracking.Count; i++)
            ActiveTrackings[i].Update(tracking[i].GetTrackingSnapshot());
    }

    /// <summary>当前 <see cref="ActiveTrackings"/> 各行分别对应的任务，用于判断是否需要重建集合。</summary>
    private readonly List<RecordPlayTimeTask> _displayedTasks = [];

    #endregion

    #region 工具栏命令

    [RelayCommand]
    private void Clear()
    {
        CancelKeywordDebounce();
        _logSink.Clear();
        _entries.ReplaceAll([]);
        // Clear 不复序号位，_lastSequenceId 保持原值即可继续增量同步。
        _lastSequenceId = _logSink.LatestSequenceId;
        _pausedBacklog.Clear();
        _pausedBacklogStartSequence = _lastSequenceId;
        PausedBacklogCount = 0;
        IsUserScrolledAway = false;
        ResetStatsFrom(_logSink.Snapshot());
        UpdateDisplayedCountText();
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (IsPaused) Resume();
        else Pause();
    }

    private void Pause()
    {
        SyncIncremental();
        IsPaused = true;
        _pausedBacklogStartSequence = _lastSequenceId;
        _pausedBacklog.Clear();
        PausedBacklogCount = 0;
    }

    private void Resume()
    {
        IsPaused = false;
        _pausedBacklog.Clear();
        PausedBacklogCount = 0;
        RebuildAll();
    }

    [RelayCommand]
    private void ScrollToBottom()
    {
        IsUserScrolledAway = false;
        if (_logList is null || Entries.Count == 0) return;
        _logList.ScrollIntoView(Entries[^1]);
    }

    public void NotifyScrolledToBottom() => IsUserScrolledAway = false;

    public void NotifyUserScrolledAway() => IsUserScrolledAway = true;

    /// <summary>
    /// 把「脱敏环境摘要 + 当前过滤后的日志」写进剪贴板，方便用户贴 issue。<br/>
    /// 缓存统计放到后台线程枚举目录；最终文本会把当前用户目录脱敏为 <c>&lt;USER&gt;</c>。
    /// </summary>
    [RelayCommand]
    private async Task CopyDiagnostics()
    {
        try
        {
            List<(ConsoleLogEntry Entry, int RepeatCount)> entries = new(Entries.Count);
            for (var i = 0; i < Entries.Count; i++)
                entries.Add((Entries[i].Entry, Entries[i].RepeatCount));
            (ExternalCacheStats coverCache, ExternalCacheStats personWorksCache) = await Task.Run(() =>
                (ExternalCacheManager.GetCoverCacheStats(), ExternalCacheManager.GetPersonWorksCacheStats()));

            StringBuilder sb = new();
            sb.Append("Version: ").AppendLine(AppVersion.DisplayVersion);
            sb.Append("Mode: ").AppendLine(ResolveRunMode());
            sb.Append("OS: ").AppendLine(RuntimeInformation.OSDescription);
            sb.Append("Runtime: ").AppendLine(RuntimeInformation.FrameworkDescription);
            sb.Append("LogDir: ").AppendLine(ConsolePaths.GetLogDirectory());
            sb.Append("Entries: ").AppendLine(Entries.Count.ToString());
            sb.Append("MinLevel: ").AppendLine(MinLevel?.ToString() ?? "(all)");
            sb.Append("Keyword: ").AppendLine(Keyword);
            sb.Append("CoverCache: ").Append(coverCache.FileCount).Append(" files, ")
                .AppendLine(ConsoleFormatHelper.FormatFileSize(coverCache.TotalBytes));
            sb.Append("PersonWorksCache: ").Append(personWorksCache.FileCount).Append(" files, ")
                .AppendLine(ConsoleFormatHelper.FormatFileSize(personWorksCache.TotalBytes));
            sb.AppendLine().AppendLine("=== Log ===");
            for (var i = 0; i < entries.Count; i++)
            {
                (ConsoleLogEntry entry, int repeatCount) = entries[i];
                sb.Append('[').Append(entry.Sequence).Append("] ").Append(entry.Level).Append(' ')
                    .Append(entry.Kind).Append(' ').Append(entry.Message);
                if (repeatCount > 1) sb.Append(" (×").Append(repeatCount).Append(')');
                sb.AppendLine();
                if (entry.Exception is not null)
                    sb.AppendLine(entry.Exception);
            }

            string text = ConsoleFormatHelper.RedactUserPaths(sb.ToString(),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
            DataPackage package = new();
            package.SetText(text);
            Clipboard.SetContent(package);
            _infoService.Info(InfoBarSeverity.Success, msg: "ConsolePage_CopyDiagnostics_Done".GetLocalized(),
                displayTimeMs: 2000);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    /// <summary>把一段文本写入剪贴板；供日志行右键菜单复用。</summary>
    public void CopyEntryText(string text)
    {
        try
        {
            DataPackage package = new();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    /// <summary>
    /// 打开日志目录。目录不存在时先创建——首次安装后用户还没产生任何日志，
    /// 此时点这个按钮应该「打开一个空目录」而不是弹个失败提示。
    /// </summary>
    [RelayCommand]
    private static async Task OpenLogDirectoryAsync()
    {
        try
        {
            string path = ConsolePaths.GetLogDirectory();
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(path);
            await Launcher.LaunchFolderAsync(folder);
        }
        catch (Exception e)
        {
            App.GetService<IInfoService>().DeveloperEvent(e: e);
        }
    }

    #endregion

    #region Mini CLI

    /// <summary>
    /// 历史导航：<c>step</c> 为 -1 表示 Up（更早），+1 表示 Down（更晚）。<br/>
    /// 首次按 Up 时先把正在编辑的半行存起来，翻到底再还原——这是所有 shell 的既定行为。
    /// </summary>
    public void NavigateHistory(int step)
    {
        if (_commandHistory.Count == 0 || step == 0) return;
        if (step < 0)
        {
            if (_historyCursor == -1)
            {
                _draftInput = CommandInput;
                _historyCursor = _commandHistory.Count - 1;
            }
            else
            {
                _historyCursor = Math.Max(0, _historyCursor + step);
            }
            CommandInput = _commandHistory[_historyCursor];
            return;
        }

        if (_historyCursor == -1) return;
        int next = _historyCursor + step;
        if (next >= _commandHistory.Count)
        {
            _historyCursor = -1;
            CommandInput = _draftInput;
        }
        else
        {
            _historyCursor = next;
            CommandInput = _commandHistory[_historyCursor];
        }
    }

    /// <summary>
    /// 输入框按下回车：先回显输入原文，再把结果写进 <see cref="ConsoleEntryKind.CommandOutput"/>
    /// 或 <see cref="ConsoleEntryKind.CommandError"/>，最后立刻刷新一次界面（不等 250ms 节拍，
    /// 否则用户会以为命令没反应）。<br/>
    /// <b>硬规则：除了 <c>clear</c> 自己，任何命令执行后都不允许清空 <see cref="Entries"/>
    /// 或调 <see cref="RebuildAll"/></b>——全部已有日志必须在原位不动，只有本次新增的
    /// 命令输入与回显被追加到末尾。刷新统一收口在 <see cref="SyncIncremental"/>，
    /// 而它只做增量追加；<see cref="RebuildAll"/> 的调用点只有
    /// <see cref="OnNavigatedTo"/>、级别/关键词变化、以及序号倒退的安全网。<br/>
    /// 异步命令与同步命令共用同一套回显路径，异常一律回显为 <see cref="ConsoleEntryKind.CommandError"/>
    /// 并上报 <see cref="IInfoService.DeveloperEvent"/>；同一时间只允许一个异步命令在跑。
    /// </summary>
    [RelayCommand]
    public async Task SubmitCommand()
    {
        string? raw = CommandInput;
        if (string.IsNullOrWhiteSpace(raw)) return;
        string trimmed = raw.Trim();
        _logSink.AppendCommand(ConsoleEntryKind.CommandInput, "> " + trimmed);
        CommandInput = string.Empty;
        _historyCursor = -1;
        _draftInput = string.Empty;

        int existingIndex = _commandHistory.FindIndex(h => string.Equals(h, trimmed, StringComparison.Ordinal));
        if (existingIndex >= 0) _commandHistory.RemoveAt(existingIndex);
        _commandHistory.Add(trimmed);

        ConsoleCommandParseResult parsed;
        try
        {
            parsed = ConsoleCommandParser.Parse(trimmed);
        }
        catch (Exception e)
        {
            AppendError("ConsolePage_CommandFailed".GetLocalized() + e.GetType().Name + ": " + e.Message);
            _infoService.DeveloperEvent(e: e);
            SyncIncremental();
            return;
        }

        if (parsed.ErrorKey is not null)
        {
            AppendError(LocalizeParseError(parsed));
            SyncIncremental();
            return;
        }

        if (IsAsyncCommand(parsed.Command))
        {
            if (_asyncCommandRunning)
            {
                AppendError("ConsolePage_CommandBusy".GetLocalized());
                SyncIncremental();
                return;
            }
            _asyncCommandRunning = true;
            try
            {
                await DispatchAsync(parsed);
            }
            catch (Exception e)
            {
                AppendError("ConsolePage_CommandFailed".GetLocalized() + e.GetType().Name + ": " + e.Message);
                _infoService.DeveloperEvent(e: e);
            }
            finally
            {
                _asyncCommandRunning = false;
                try
                {
                    SyncIncremental();
                }
                catch (Exception e)
                {
                    _infoService.DeveloperEvent(e: e);
                }
            }
            return;
        }

        try
        {
            Dispatch(parsed);
        }
        catch (Exception e)
        {
            AppendError("ConsolePage_CommandFailed".GetLocalized() + e.GetType().Name + ": " + e.Message);
            _infoService.DeveloperEvent(e: e);
        }
        finally
        {
            // 只增量追加本次新增的命令输入与回显，不清空任何已有日志
            SyncIncremental();
        }
    }

    private static string LocalizeParseError(ConsoleCommandParseResult parsed)
    {
        if (parsed.ErrorKey is null) return string.Empty;
        if (parsed.ErrorArgs.Count == 0) return parsed.ErrorKey.GetLocalized();
        object[] args = new object[parsed.ErrorArgs.Count];
        for (var i = 0; i < parsed.ErrorArgs.Count; i++) args[i] = parsed.ErrorArgs[i];
        return parsed.ErrorKey.GetLocalized(args);
    }

    /// <summary>Tab 多候选时回显候选项列表；只追加输出，不执行命令也不清空已有日志。</summary>
    public void ShowCompletionCandidates(IReadOnlyList<string> candidates)
    {
        if (candidates.Count == 0) return;
        try
        {
            AppendOutput("ConsolePage_Completion_Candidates".GetLocalized() + string.Join("  ", candidates));
            SyncIncremental();
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    private void AppendOutput(string text) =>
        _logSink.AppendCommand(ConsoleEntryKind.CommandOutput, text);

    private void AppendError(string text) =>
        _logSink.AppendCommand(ConsoleEntryKind.CommandError, text);

    private void Dispatch(ConsoleCommandParseResult parsed)
    {
        switch (parsed.Command)
        {
            case ConsoleCommand.Help: Help(); break;
            case ConsoleCommand.Game: Game(parsed.Args); break;
            case ConsoleCommand.Track: Track(); break;
            case ConsoleCommand.ConfigList: ConfigList(parsed.Args); break;
            case ConsoleCommand.ConfigGet: ConfigGet(parsed.Args); break;
            case ConsoleCommand.TrayRebuild: TrayRebuild(); break;
            case ConsoleCommand.NotifySummary: NotifySummary(); break;
            case ConsoleCommand.NotifyBreak: NotifyBreak(); break;
            case ConsoleCommand.Gc: Gc(); break;
            case ConsoleCommand.Clear: Clear(); break;
            case ConsoleCommand.TaskList: TaskList(); break;
            case ConsoleCommand.Staff: Staff(parsed.Args); break;
            case ConsoleCommand.Errors: Errors(parsed.Args); break;
            default: AppendError("ConsolePage_UnknownCommand".GetLocalized()); break;
        }
    }

    private void Help()
    {
        ConsoleCommand[] commands =
        [
            ConsoleCommand.Help, ConsoleCommand.Env, ConsoleCommand.Game, ConsoleCommand.Track,
            ConsoleCommand.ConfigList, ConsoleCommand.ConfigGet, ConsoleCommand.TrayRebuild,
            ConsoleCommand.NotifySummary, ConsoleCommand.NotifyBreak, ConsoleCommand.Gc,
            ConsoleCommand.Clear, ConsoleCommand.CacheStats, ConsoleCommand.CacheClear,
            ConsoleCommand.TaskList, ConsoleCommand.PluginList, ConsoleCommand.Staff,
            ConsoleCommand.Errors,
        ];
        StringBuilder sb = new("ConsolePage_Help_Header".GetLocalized());
        for (var i = 0; i < commands.Length; i++)
        {
            string? usageKey = ConsoleCommandParser.UsageOf(commands[i]);
            if (usageKey is not null) sb.AppendLine().Append("  ").Append(usageKey.GetLocalized());
        }
        AppendOutput(sb.ToString());
    }

    /// <summary>
    /// 「路径 + 体积」一行；文件不存在时写 <c>N/A</c>，不为了打个体裁去创建空文件。
    /// </summary>
    private static string DescribeFile(string path)
    {
        if (!File.Exists(path)) return path + " (N/A)";
        return path + " (" + ConsoleFormatHelper.FormatFileSize(new FileInfo(path).Length) + ")";
    }

    private static string ResolveRunMode()
    {
        if (RuntimeHelper.IsMSIX) return "MSIX";
        return AppStoragePaths.IsPortable ? "Portable" : "Unpackaged";
    }

    private void Game(IReadOnlyList<string> args)
    {
        string query = args[0].Trim();
        if (query.Length == 0)
        {
            AppendError("ConsolePage_Game_EmptyQuery".GetLocalized());
            return;
        }

        List<Galgame> matches = [];
        Galgame? exact = null;
        for (var i = 0; i < _galgameCollectionService.Galgames.Count; i++)
        {
            Galgame game = _galgameCollectionService.Galgames[i];
            if (!MatchesGameExact(game, query)) continue;
            exact = game;
            break;
        }

        if (exact is not null)
        {
            matches.Add(exact);
        }
        else
        {
            // 精确匹配没中才做子串模糊匹配，且最多 5 条——控制台不是搜索结果页，
            // 一次刷出整个库会把真正的日志冲掉。
            const int maxResults = 5;
            for (var i = 0; i < _galgameCollectionService.Galgames.Count && matches.Count < maxResults; i++)
            {
                Galgame game = _galgameCollectionService.Galgames[i];
                if (MatchesGameFuzzy(game, query))
                    matches.Add(game);
            }
        }

        if (matches.Count == 0)
        {
            AppendError("ConsolePage_Game_NoMatch".GetLocalized() + query);
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < matches.Count; i++)
        {
            Galgame game = matches[i];
            // ProcessName / ExePath 走 PreferredLocalInstallation.LocalConfig，
            // 不读游戏级那两个 [Obsolete] 属性——否则每条匹配都刷两条 CS0618 警告。
            LocalInstallationConfig? config = game.PreferredLocalInstallation?.LocalConfig;
            sb.Append("Uuid: ").AppendLine(game.Uuid.ToString("D"));
            sb.Append("Name: ").AppendLine(game.Name.Value);
            sb.Append("ChineseName: ").AppendLine(DescribeText(game.ChineseName.Value));
            sb.Append("OriginalName: ").AppendLine(DescribeText(game.OriginalName.Value));
            sb.Append("BangumiId: ").AppendLine(DescribeExternalId(game, RssType.Bangumi));
            sb.Append("VndbId: ").AppendLine(DescribeExternalId(game, RssType.Vndb));
            sb.Append("TotalPlayTime: ").Append(game.TotalPlayTime).AppendLine("m");
            sb.Append("LastPlayTime: ")
                .AppendLine(game.LastPlayTime == DateTime.MinValue ? "N/A" : game.LastPlayTime.ToString("yyyy-MM-dd HH:mm"));
            sb.Append("ProcessName: ").AppendLine(string.IsNullOrEmpty(config?.ProcessName) ? "N/A" : config!.ProcessName);
            sb.Append("ExePath: ").AppendLine(string.IsNullOrEmpty(config?.ExePath) ? "N/A" : config!.ExePath);
            if (i < matches.Count - 1) sb.AppendLine();
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    private static bool MatchesGameExact(Galgame game, string query)
    {
        if (game.Uuid.ToString("D").Equals(query, StringComparison.OrdinalIgnoreCase) ||
            game.Uuid.ToString("N").Equals(query, StringComparison.OrdinalIgnoreCase))
            return true;
        if (TextEquals(game.Name.Value, query) || TextEquals(game.ChineseName.Value, query) ||
            TextEquals(game.OriginalName.Value, query))
            return true;
        return IdEquals(ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Bangumi), query, bangumi: true) ||
               IdEquals(ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Vndb), query, bangumi: false);
    }

    private static bool MatchesGameFuzzy(Galgame game, string query) =>
        TextContains(game.Name.Value, query) || TextContains(game.ChineseName.Value, query) ||
        TextContains(game.OriginalName.Value, query) ||
        IdContains(ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Bangumi), query) ||
        IdContains(ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Vndb), query);

    private static bool TextEquals(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Equals(query, StringComparison.OrdinalIgnoreCase);

    private static bool TextContains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static bool IdEquals(string? stored, string query, bool bangumi)
    {
        if (string.IsNullOrWhiteSpace(stored)) return false;
        string storedTrimmed = stored.Trim();
        if (storedTrimmed.Equals(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (bangumi)
        {
            int? storedId = ExternalWebsiteHelper.TryParseBangumiId(storedTrimmed);
            int? queryId = ExternalWebsiteHelper.TryParseBangumiId(query);
            return storedId is not null && queryId == storedId;
        }

        string? storedVndb = ExternalWebsiteHelper.NormalizeVndbId(storedTrimmed);
        string? queryVndb = ExternalWebsiteHelper.NormalizeVndbId(query);
        return storedVndb is not null && string.Equals(storedVndb, queryVndb, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IdContains(string? stored, string query) =>
        !string.IsNullOrWhiteSpace(stored) && stored.Trim().Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string DescribeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "N/A" : value;

    private static string DescribeExternalId(Galgame game, RssType type)
    {
        string? id = ExternalWebsiteHelper.GetIdSafely(game.Ids, type);
        return string.IsNullOrWhiteSpace(id) ? "N/A" : id;
    }

    private void Track()
    {
        List<TrackingSnapshot> snapshots = [];
        foreach (BgTaskBase task in _bgTaskService.GetBgTasks())
        {
            if (task is not RecordPlayTimeTask playTimeTask) continue;
            if (!playTimeTask.IsTracking) continue;
            snapshots.Add(playTimeTask.GetTrackingSnapshot());
        }

        if (snapshots.Count == 0)
        {
            AppendOutput("ConsolePage_Track_None".GetLocalized());
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < snapshots.Count; i++)
        {
            TrackingSnapshot s = snapshots[i];
            sb.AppendLine("Game: " + s.GameName);
            sb.AppendLine("ProcessId: " + (s.ProcessId?.ToString() ?? "N/A"));
            sb.AppendLine("WallClock: " + ConsoleFormatHelper.FormatWallClock(s.WallClock));
            sb.AppendLine("RecordedMinutes: " + s.RecordedMinutes);
            sb.AppendLine("MinutesToBreakReminder: " + (s.MinutesToBreakReminder?.ToString() ?? "N/A"));
            if (i < snapshots.Count - 1) sb.AppendLine();
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    private void ConfigList(IReadOnlyList<string> args)
    {
        string? prefix = args.Count > 0 ? args[0] : null;
        IReadOnlyList<ConsoleConfigKey> keys = ConsoleConfigKeys.List(prefix);
        if (keys.Count == 0)
        {
            AppendOutput("ConsolePage_ConfigList_Empty".GetLocalized() + (prefix ?? string.Empty));
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < keys.Count; i++)
        {
            ConsoleConfigKey key = keys[i];
            sb.Append(key.Key.PadRight(34)).Append(' ').Append(key.ValueKind.ToString().PadRight(7))
                .Append(' ').AppendLine(key.Description.GetLocalized());
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    /// <summary>
    /// <c>config get</c> 的读取分发。<b>必须用静态 switch，严禁反射</b>：客户端是
    /// <c>PublishTrimmed=true</c> 的自包含便携包，反射泛型方法在裁剪后取不到，
    /// 且 AGENTS.md 的 Hard Constraints 明确禁止引入需要反射的功能。<br/>
    /// <see cref="ConsoleConfigValueKind"/> 是白名单里逐条核对过的真实存储类型，
    /// 因此这里的 <c>T</c> 与 LiteDB 里 JSON 的实际类型一定匹配，不会反序列化失败。
    /// </summary>
    private void ConfigGet(IReadOnlyList<string> args)
    {
        if (!ConsoleConfigKeys.TryGet(args[0], out ConsoleConfigKey? info) || info is null)
        {
            AppendError("ConsolePage_ConfigGet_NotWhitelisted".GetLocalized() + args[0]);
            return;
        }

        string? raw = null;
        switch (info.ValueKind)
        {
            case ConsoleConfigValueKind.Bool:
                raw = (_localSettingsService.ReadSettingAsync<bool>(info.Key).Result).ToString();
                break;
            case ConsoleConfigValueKind.Int:
                raw = (_localSettingsService.ReadSettingAsync<int>(info.Key).Result).ToString();
                break;
            case ConsoleConfigValueKind.String:
                raw = _localSettingsService.ReadSettingAsync<string>(info.Key).Result;
                break;
        }
        AppendOutput(info.Key + " = " + ConsoleConfigKeys.FormatValue(info.Key, raw));
    }

    private void TrayRebuild()
    {
        App.GetService<TrayMenuService>().Rebuild();
        AppendOutput("ConsolePage_Tray_Ok".GetLocalized());
    }

    /// <summary>
    /// 手动触发一次「本次游玩小结」气泡。<b>不修改任何游戏数据</b>——时长取 0，
    /// 只验证气泡链路本身是否通畅。<see cref="NotificationIcon.None"/> 与真实气泡保持一致。
    /// </summary>
    private void NotifySummary()
    {
        bool timeAsHour = _localSettingsService.ReadSettingAsync<bool>(KeyValues.TimeAsHour).Result;
        string title = PlayTimeSummaryHelper.FormatTitle(null, "RecordPlayTimeTask_PlayTimeSummary_Title".GetLocalized());
        string message = PlayTimeSummaryHelper.FormatMessage(0, 0, timeAsHour,
            "RecordPlayTimeTask_PlayTimeSummary_Msg".GetLocalized(), "Minute".GetLocalized());
        if (App.SystemTray is null)
        {
            AppendError("ConsolePage_Notify_NoTray".GetLocalized());
            return;
        }
        App.SystemTray.ShowNotification(title, message, NotificationIcon.None);
        AppendOutput("ConsolePage_Notify_Sent".GetLocalized());
    }

    /// <summary>
    /// 手动触发一次「休息提醒」气泡。参数与 <c>RecordPlayTimeTask</c> 里真实的那次完全一致
    /// （<c>sound: false</c>、<c>respectQuietTime: true</c>），否则测出来的不是用户会听到的样子。
    /// </summary>
    private void NotifyBreak()
    {
        bool timeAsHour = _localSettingsService.ReadSettingAsync<bool>(KeyValues.TimeAsHour).Result;
        string title = PlayTimeSummaryHelper.FormatTitle(null, "RecordPlayTimeTask_BreakReminder_Title".GetLocalized());
        string message = BreakReminderHelper.FormatMessage(0, timeAsHour,
            "RecordPlayTimeTask_BreakReminder_Msg".GetLocalized(), "Minute".GetLocalized());
        if (App.SystemTray is null)
        {
            AppendError("ConsolePage_Notify_NoTray".GetLocalized());
            return;
        }
        App.SystemTray.ShowNotification(title, message, NotificationIcon.None,
            sound: false, respectQuietTime: true);
        AppendOutput("ConsolePage_Notify_Sent".GetLocalized());
    }

    private void Gc()
    {
        long before = GC.GetTotalMemory(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long after = GC.GetTotalMemory(false);
        // 两个标签各自本地化且都自带分隔，中间值紧跟 MB，不跨行——一条输出就是一行。
        AppendOutput("ConsolePage_Gc_Before".GetLocalized() + before / (1024 * 1024) + " MB" +
                     "ConsolePage_Gc_After".GetLocalized() + after / (1024 * 1024) + " MB");
    }
    #endregion

    #region 自动滚底

    /// <summary>
    /// 页面持有的 <see cref="Microsoft.UI.Xaml.Controls.ListView"/> 引用。<br/>
    /// 由 <c>ConsolePage</c> 在 Loaded 时注入、Unloaded 时清空，View 层反向持有 ViewModel
    /// 是为了让 <c>ScrollIntoView</c> 只在页面活着的时候被调用。
    /// </summary>
    private ListView? _logList;

    public void AttachLogList(ListView list) => _logList = list;

    public void DetachLogList() => _logList = null;

    private void ScrollToEndIfNeeded()
    {
        if (!AutoScroll || IsUserScrolledAway) return;
        if (_logList is null) return;
        if (Entries.Count == 0) return;
        _logList.ScrollIntoView(Entries[^1]);
    }

    #endregion
}

/// <summary>
/// 「最小级别」下拉的一项；用非空对象包装 <c>null</c>，避免 WinUI ComboBox 将 null 视为未选中而不渲染。
/// <see cref="Level"/> 为 <c>null</c> 表示不限级别。
/// </summary>
public sealed partial class ConsoleLevelOption : ObservableObject
{
    private readonly Action<LogEventLevel?>? _onSelect;

    public LogEventLevel? Level { get; }
    public string Label { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    private int _count;

    [ObservableProperty] private bool _isSelected;

    public string DisplayText => $"{Label} ({Count})";

    public ConsoleLevelOption(LogEventLevel? level, string label, Action<LogEventLevel?>? onSelect = null)
    {
        Level = level;
        Label = label;
        _onSelect = onSelect;
    }

    [RelayCommand]
    private void Select()
    {
        _onSelect?.Invoke(Level);
        IsSelected = true;
        OnPropertyChanged(nameof(IsSelected));
    }
}

/// <summary>
/// 追踪区的一行：一个正在追踪的游戏。<br/>
/// 做成可变更对象而不是每 250ms 重建字符串集合：原地改属性只触发绑定层刷新文字，
/// 重建集合会让 ItemsControl 重新实例化整行，肉眼看得到闪。
/// </summary>
public partial class ConsoleTrackingItem : ObservableObject
{
    /// <summary>整行文本，等宽显示；标签与数值的拼接都在这里一次做完。</summary>
    [ObservableProperty] private string _text = string.Empty;

    /// <summary>
    /// 用一份新快照刷新本行。<br/>
    /// 每次都重算整行文本而不是逐段拼：这一行只有十几个字段，重算的成本远低于
    /// 维护六个独立属性的通知顺序，也不会出现「PID 已更新、墙钟还是旧的」中间态。
    /// </summary>
    public void Update(TrackingSnapshot snapshot)
    {
        StringBuilder sb = new();
        sb.Append("\u25CF ").Append("ConsolePage_Tracking".GetLocalized()).Append("  ");
        sb.Append(snapshot.GameName);
        if (snapshot.ProcessId is { } pid) sb.Append(" (PID ").Append(pid).Append(')');
        sb.Append("  |  ").Append("ConsolePage_Tracking_Run".GetLocalized()).Append(' ')
            .Append(ConsoleFormatHelper.FormatWallClock(snapshot.WallClock));
        sb.Append("  |  ").Append("ConsolePage_Tracking_Recorded".GetLocalized()).Append(' ')
            .Append(snapshot.RecordedMinutes).Append('m');
        if (snapshot.MinutesToBreakReminder is { } remaining)
            sb.Append("  |  ").Append("ConsolePage_Tracking_Break".GetLocalized()).Append(' ')
                .Append(remaining).Append('m');
        Text = sb.ToString();
    }
}
