using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Sources;

namespace GalgameManager.ViewModels;

public sealed record AnnualReportMetricViewModel(string Label, string Value, string Description)
{
    public bool HasDescription => !string.IsNullOrEmpty(Description);
}

public sealed record AnnualReportMonthActivityViewModel(
    int Month,
    string MinutesText,
    string ToolTipText,
    double BarHeight,
    bool IsActive);

public sealed partial class AnnualReportMonthViewModel(ReportMonthStat stat, IAnnualReportPageNavigator navigator) : ObservableObject
{
    public ReportMonthStat Stat { get; } = stat;
    public int Month => Stat.Month;
    public bool IsActive => Stat.Minutes > 0;
    public string Label => new DateTime(2000, Month, 1).ToString("MMMM", System.Globalization.CultureInfo.CurrentCulture);
    public string MinutesText => AnnualReportSubPageViewModelBase.FormatMinutes(Stat.Minutes);
    public string ToolTipText => $"{Label} · {MinutesText}";
    public string GameCountText => "AnnualReportPage_GamesCount".GetLocalized(Stat.GameCount);
    public AnnualReportGameViewModel? TopGame { get; init; }
    public bool HasTopGame => TopGame is not null;
    public string TopGameName => TopGame?.Game.Name ?? string.Empty;
    public Action<AnnualReportMonthViewModel>? SelectMonthCallback { get; init; }
    [ObservableProperty] private double _barValue;
    [ObservableProperty] private double _barHeight;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarOpacity))]
    [NotifyPropertyChangedFor(nameof(SelectedIndicatorOpacity))]
    [NotifyPropertyChangedFor(nameof(SelectedBackgroundOpacity))]
    [NotifyPropertyChangedFor(nameof(LabelOpacity))]
    private bool _isSelected;
    public double BarOpacity => Stat.Minutes <= 0 ? 1 : IsSelected ? 1 : 0.6;
    public double SelectedIndicatorOpacity => IsSelected ? 1 : 0;
    public double SelectedBackgroundOpacity => IsSelected ? 1 : 0;
    public double LabelOpacity => IsSelected ? 1 : 0.7;

    [RelayCommand]
    private void Select() => SelectMonthCallback?.Invoke(this);

    [RelayCommand]
    private void ShowWorks()
    {
        navigator.NavigateTo(AnnualReportPage.Works, new AnnualReportSelection { Month = Month });
    }
}

public sealed record AnnualReportQuarterViewModel(int Quarter, string MinutesText, string GameCountText, double BarValue)
{
    public string QuarterLabel => $"Q{Quarter}";
}

public sealed partial class AnnualReportTagViewModel(ReportTagStat stat, IAnnualReportPageNavigator navigator) : ObservableObject
{
    public ReportTagStat Stat { get; } = stat;
    public string Name => Stat.Name;
    public string GameCountText => "AnnualReportPage_GamesCount".GetLocalized(Stat.GameCount);
    public string MinutesText => AnnualReportSubPageViewModelBase.FormatMinutes(Stat.Minutes);
    public double BarValue { get; set; }

    [RelayCommand]
    private void ShowWorks()
    {
        navigator.NavigateTo(AnnualReportPage.Works, new AnnualReportSelection { Tag = Name });
    }
}

public sealed partial class AnnualReportProductionItemViewModel(
    ReportProductionStat stat,
    AnnualReportSelection selection,
    IAnnualReportPageNavigator navigator) : ObservableObject
{
    public ReportProductionStat Stat { get; } = stat;
    public string Name => Stat.Name;
    public string GameCountText => "AnnualReportPage_GamesCount".GetLocalized(Stat.GameCount);
    public string MinutesText => AnnualReportSubPageViewModelBase.FormatMinutes(Stat.Minutes);
    public double BarValue { get; set; }

    [RelayCommand]
    private void ShowWorks()
    {
        navigator.NavigateTo(AnnualReportPage.Works, selection);
    }
}

public sealed partial class AnnualReportSourceTypeViewModel(
    ReportSourceTypeStat stat,
    IAnnualReportPageNavigator navigator) : ObservableObject
{
    public ReportSourceTypeStat Stat { get; } = stat;
    public string Label => Stat.SourceType.GetLocalized();
    public string GameCountText => "AnnualReportPage_GamesCount".GetLocalized(Stat.GameCount);
    public string EntryCountText => "AnnualReportPage_EntriesCount".GetLocalized(Stat.EntryCount);
    public double BarValue { get; set; }

    [RelayCommand]
    private void ShowWorks()
    {
        navigator.NavigateTo(AnnualReportPage.Works, new AnnualReportSelection { SourceType = Stat.SourceType });
    }
}

public sealed record AnnualReportRatingViewModel(int Rating, string GameCountText, double BarValue);

public sealed record AnnualReportStatusViewModel(PlayType Status, string Label, string GameCountText, double BarValue);

public sealed record AnnualReportDurationBucketViewModel(string Label, string GameCountText, double BarValue);
