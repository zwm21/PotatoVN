using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportRhythmViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMonthViewModel> _months = [];
    [ObservableProperty] private ObservableCollection<AnnualReportQuarterViewModel> _quarters = [];
    [ObservableProperty] private bool _showInsights;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Months = new ObservableCollection<AnnualReportMonthViewModel>();
        Quarters = new ObservableCollection<AnnualReportQuarterViewModel>();
        ShowInsights = false;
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
                BarValue = maxMinutes > 0 ? (double)month.Minutes / maxMinutes * 100 : 0
            };
            Months.Add(item);
        }

        foreach (ReportQuarterStat quarter in result.Rhythm.Quarters)
        {
            Quarters.Add(new AnnualReportQuarterViewModel(
                quarter.Quarter,
                FormatMinutes(quarter.Minutes),
                "AnnualReportPage_GamesCount".GetLocalized(quarter.GameCount)));
        }

        ShowInsights = result.Rhythm.ShowInsights;
    }
}
