using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportRhythmViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMonthViewModel> _months = [];
    [ObservableProperty] private ObservableCollection<AnnualReportQuarterViewModel> _quarters = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMonthLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedMonthMinutesText))]
    [NotifyPropertyChangedFor(nameof(SelectedMonthGameCountText))]
    [NotifyPropertyChangedFor(nameof(HasSelectedTopGame))]
    [NotifyPropertyChangedFor(nameof(SelectedTopGameName))]
    [NotifyPropertyChangedFor(nameof(SelectedCoverPath))]
    private AnnualReportMonthViewModel? _selectedMonth;
    [ObservableProperty] private bool _showInsights;
    [ObservableProperty] private double _chartMaxBarHeight = 140;
    private AnnualReportMonthViewModel? _previousSelectedMonth;

    public string SelectedMonthLabel => SelectedMonth?.Label ?? string.Empty;
    public string SelectedMonthMinutesText => SelectedMonth?.MinutesText ?? string.Empty;
    public string SelectedMonthGameCountText => SelectedMonth?.GameCountText ?? string.Empty;
    public bool HasSelectedTopGame => SelectedMonth?.HasTopGame == true;
    public string SelectedTopGameName => SelectedMonth?.TopGame?.Game.Name ?? string.Empty;
    public string? SelectedCoverPath => SelectedMonth?.TopGame?.Game.CoverPath;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Months = new ObservableCollection<AnnualReportMonthViewModel>();
        Quarters = new ObservableCollection<AnnualReportQuarterViewModel>();
        ShowInsights = false;
        if (_previousSelectedMonth is not null)
            _previousSelectedMonth.IsSelected = false;
        _previousSelectedMonth = null;
        SelectedMonth = null;
        if (result is null)
            return;

        long maxMinutes = result.Rhythm.Months.Max(month => month.Minutes);
        foreach (ReportMonthStat month in result.Rhythm.Months)
        {
            AnnualReportMonthViewModel item = new(month, Context.Navigator)
            {
                TopGame = month.TopGame is null
                    ? null
                    : new AnnualReportGameViewModel(month.TopGame, Context.Navigator),
                SelectMonthCallback = OnMonthSelected,
                BarValue = maxMinutes > 0 ? (double)month.Minutes / maxMinutes * 100 : 0
            };
            Months.Add(item);
        }

        RecalculateBarHeights();
        SelectedMonth = Months.FirstOrDefault(month => month.Stat.Minutes > 0) ?? Months.FirstOrDefault();

        long maxQuarterMinutes = result.Rhythm.Quarters.Max(quarter => quarter.Minutes);
        foreach (ReportQuarterStat quarter in result.Rhythm.Quarters)
        {
            Quarters.Add(new AnnualReportQuarterViewModel(
                quarter.Quarter,
                FormatMinutes(quarter.Minutes),
                "AnnualReportPage_GamesCount".GetLocalized(quarter.GameCount),
                maxQuarterMinutes > 0 ? (double)quarter.Minutes / maxQuarterMinutes * 100 : 0));
        }

        ShowInsights = result.Rhythm.ShowInsights;
    }

    partial void OnSelectedMonthChanged(AnnualReportMonthViewModel? value)
    {
        if (_previousSelectedMonth is not null && _previousSelectedMonth != value)
            _previousSelectedMonth.IsSelected = false;
        _previousSelectedMonth = value;
        if (value is not null)
            value.IsSelected = true;
    }

    private void OnMonthSelected(AnnualReportMonthViewModel month) => SelectedMonth = month;

    public void UpdateChartMaxBarHeight(double height)
    {
        double clamped = Math.Max(40, height);
        if (Math.Abs(clamped - ChartMaxBarHeight) < 0.5)
            return;
        ChartMaxBarHeight = clamped;
        RecalculateBarHeights();
    }

    private void RecalculateBarHeights()
    {
        long maxMinutes = Months.Count == 0 ? 0 : Months.Max(month => month.Stat.Minutes);
        if (maxMinutes <= 0)
        {
            foreach (AnnualReportMonthViewModel month in Months)
                month.BarHeight = 4;
            return;
        }

        double usableHeight = Math.Max(12, ChartMaxBarHeight - 12);
        foreach (AnnualReportMonthViewModel month in Months)
            month.BarHeight = month.Stat.Minutes <= 0
                ? 4
                : 12 + usableHeight * month.Stat.Minutes / maxMinutes;
    }

    [RelayCommand]
    private void OpenSelectedTopGame() => SelectedMonth?.TopGame?.OpenCommand.Execute(null);
}
