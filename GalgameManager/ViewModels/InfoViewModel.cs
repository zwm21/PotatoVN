using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public enum InfoSeverityFilter
{
    All,
    Error,
    Warning,
    Info,
}

public partial class InfoViewModel : ObservableObject, INavigationAware
{
    public ObservableCollection<BgTaskViewModel> BgTasks { get; } = new();
    public ObservableCollection<InfoItemViewModel> FilteredInfos { get; } = new();

    [ObservableProperty] private ObservableCollection<Info> _infos = new();
    [ObservableProperty] private Visibility _noBgTaskVisibility = Visibility.Collapsed;
    [ObservableProperty] private bool _bgTaskExpanded;
    [ObservableProperty] private Visibility _noInfoVisibility = Visibility.Collapsed;
    [ObservableProperty] private bool _infoExpanded;
    [ObservableProperty] private bool _hasBgTasks;
    [ObservableProperty] private bool _hasInfos;
    [ObservableProperty] private bool _hasFilteredInfos;
    [ObservableProperty] private bool _showEmptyFiltered;
    [ObservableProperty] private string _bgTaskCountText = "0";
    [ObservableProperty] private string _infoCountText = "0";
    [ObservableProperty] private bool _isFilterAll = true;
    [ObservableProperty] private bool _isFilterError;
    [ObservableProperty] private bool _isFilterWarning;
    [ObservableProperty] private bool _isFilterInfo;

    private readonly IBgTaskService _bgTaskService;
    private readonly IInfoService _infoService;
    private readonly ILocalSettingsService? _localSettingsService;
    private readonly Func<string, string> _localizer;
    private InfoSeverityFilter _selectedFilter = InfoSeverityFilter.All;

    public InfoViewModel(IBgTaskService bgTaskService, IInfoService infoService)
        : this(bgTaskService, infoService, null, static key => key.GetLocalized())
    {
    }

    internal InfoViewModel(
        IBgTaskService bgTaskService,
        IInfoService infoService,
        ILocalSettingsService? localSettingsService,
        Func<string, string> localizer)
    {
        _bgTaskService = bgTaskService;
        _infoService = infoService;
        _localSettingsService = localSettingsService;
        _localizer = localizer;
    }

    public void OnNavigatedTo(object parameter)
    {
        BgTasks.Clear();
        foreach (BgTaskBase task in _bgTaskService.GetBgTasks())
        {
            if (task != null)
                BgTasks.Add(new BgTaskViewModel(task));
        }

        ILocalSettingsService? settings = _localSettingsService ?? App.GetService<ILocalSettingsService>();
        _ = settings?.RemoveSettingAsync(KeyValues.LastError); // 打开消息界面后才移除崩溃记录

        Infos = _infoService.Infos;
        foreach (Info info in Infos)
            info.Read = true;
        if (_infoService.Infos.Count > 0)
            _infoService.Infos.Move(0, 0); // 触发 CollectionChanged 事件以便更新未读信息数

        _bgTaskService.BgTaskAdded += AddBgTask;
        _bgTaskService.BgTaskRemoved += RemoveBgTask;
        BgTasks.CollectionChanged += HandleCollectionChanged;
        Infos.CollectionChanged += HandleCollectionChanged;

        RebuildState();
    }

    public void OnNavigatedFrom()
    {
        _bgTaskService.BgTaskAdded -= AddBgTask;
        _bgTaskService.BgTaskRemoved -= RemoveBgTask;
        BgTasks.CollectionChanged -= HandleCollectionChanged;
        Infos.CollectionChanged -= HandleCollectionChanged;
        foreach (BgTaskViewModel vm in BgTasks)
            vm.Detach();
        BgTasks.Clear();
    }

    [RelayCommand]
    private void FilterAll() => SetFilter(InfoSeverityFilter.All);

    [RelayCommand]
    private void FilterError() => SetFilter(InfoSeverityFilter.Error);

    [RelayCommand]
    private void FilterWarning() => SetFilter(InfoSeverityFilter.Warning);

    [RelayCommand]
    private void FilterInfo() => SetFilter(InfoSeverityFilter.Info);

    [RelayCommand]
    private void ClearInfos()
    {
        if (Infos.Count == 0) return;
        Infos.Clear();
        RebuildState();
    }

    internal void SetFilter(InfoSeverityFilter filter)
    {
        _selectedFilter = filter;
        IsFilterAll = filter == InfoSeverityFilter.All;
        IsFilterError = filter == InfoSeverityFilter.Error;
        IsFilterWarning = filter == InfoSeverityFilter.Warning;
        IsFilterInfo = filter == InfoSeverityFilter.Info;
        RebuildFilteredInfos();
    }

    internal static bool MatchesFilter(InfoBarSeverity severity, InfoSeverityFilter filter) => filter switch
    {
        InfoSeverityFilter.Error => severity == InfoBarSeverity.Error,
        InfoSeverityFilter.Warning => severity == InfoBarSeverity.Warning,
        InfoSeverityFilter.Info => severity is InfoBarSeverity.Informational or InfoBarSeverity.Success,
        _ => true,
    };

    private void AddBgTask(BgTaskBase task)
    {
        BgTasks.Add(new BgTaskViewModel(task));
    }

    private void RemoveBgTask(BgTaskBase task)
    {
        BgTaskViewModel? vm = BgTasks.FirstOrDefault(item => item.Task == task);
        if (vm is null) return;
        vm.Detach();
        BgTasks.Remove(vm);
    }

    private void RebuildState()
    {
        HasBgTasks = BgTasks.Count > 0;
        HasInfos = Infos.Count > 0;
        BgTaskCountText = BgTasks.Count.ToString();
        InfoCountText = Infos.Count.ToString();
        NoBgTaskVisibility = HasBgTasks ? Visibility.Collapsed : Visibility.Visible;
        NoInfoVisibility = HasInfos ? Visibility.Collapsed : Visibility.Visible;
        BgTaskExpanded = HasBgTasks;
        InfoExpanded = HasInfos;
        RebuildFilteredInfos();
    }

    private void RebuildFilteredInfos()
    {
        string copyTooltip = _localizer("InfoPage_CopyMessageTooltip");
        FilteredInfos.Clear();
        foreach (Info info in Infos)
        {
            if (MatchesFilter(info.Severity, _selectedFilter))
                FilteredInfos.Add(new InfoItemViewModel(info, copyTooltip));
        }

        HasFilteredInfos = FilteredInfos.Count > 0;
        ShowEmptyFiltered = HasInfos && !HasFilteredInfos;
    }

    private void HandleCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildState();
    }
}

public sealed class InfoItemViewModel
{
    public Info Source { get; }
    public string Title => Source.Title ?? string.Empty;
    public string Message => Source.Message ?? string.Empty;
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);
    public bool IsInfoSeverity => Source.Severity == InfoBarSeverity.Informational;
    public bool IsSuccessSeverity => Source.Severity == InfoBarSeverity.Success;
    public bool IsWarningSeverity => Source.Severity == InfoBarSeverity.Warning;
    public bool IsErrorSeverity => Source.Severity == InfoBarSeverity.Error;
    public string CopyTooltip { get; }

    public string CopyText => HasTitle && HasMessage
        ? $"{Title}{Environment.NewLine}{Message}"
        : HasTitle ? Title : Message;

    public InfoItemViewModel(Info source, string copyTooltip)
    {
        Source = source;
        CopyTooltip = copyTooltip;
    }
}

public partial class BgTaskViewModel : ObservableObject
{
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private bool _hasProgressText;
    [ObservableProperty] private bool _isIndeterminate = true;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private Visibility _cancelButtonVisibility = Visibility.Collapsed;
    [ObservableProperty] private string _cancelButtonText = "Cancel".GetLocalized();
    [ObservableProperty] private bool _isCancelEnabled;
    public readonly BgTaskBase Task;

    public BgTaskViewModel(BgTaskBase task)
    {
        Task = task;
        Task.OnProgress += Update;
        Update(Task.CurrentProgress);
        UpdateCancelVisibility();
    }

    public void Detach() => Task.OnProgress -= Update;

    private void Update(Progress progress)
    {
        Title = Task.Title;
        StatusMessage = progress.Message ?? string.Empty;
        Message = $"{progress.Message}, {progress.Current} / {progress.Total}";

        if (progress.Total > 0)
        {
            long current = Math.Clamp(progress.Current, 0, progress.Total);
            IsIndeterminate = false;
            ProgressPercent = current * 100.0 / progress.Total;
            ProgressText = $"{current} / {progress.Total}";
            HasProgressText = true;
        }
        else
        {
            IsIndeterminate = true;
            ProgressPercent = 0;
            ProgressText = string.Empty;
            HasProgressText = false;
        }

        UpdateCancelVisibility();
    }

    private void UpdateCancelVisibility()
    {
        if (Task.IsCancelled)
        {
            CanCancel = false;
            CancelButtonVisibility = Visibility.Visible;
            IsCancelEnabled = false;
            CancelButtonText = "BgTask_Cancelling".GetLocalized();
        }
        else if (Task.CanCancel && Task.IsRunning)
        {
            CanCancel = true;
            CancelButtonVisibility = Visibility.Visible;
            IsCancelEnabled = true;
            CancelButtonText = "Cancel".GetLocalized();
        }
        else
        {
            CanCancel = false;
            CancelButtonVisibility = Visibility.Collapsed;
            IsCancelEnabled = false;
            CancelButtonText = "Cancel".GetLocalized();
        }
    }

    [RelayCommand]
    private async Task CancelTask()
    {
        try
        {
            await Task.CancelAsync();
            UpdateCancelVisibility();
        }
        catch (Exception e)
        {
            App.GetService<IInfoService>().Info(
                InfoBarSeverity.Error,
                "BgTask_CancelFailed".GetLocalized(),
                e.Message);
        }
    }
}
