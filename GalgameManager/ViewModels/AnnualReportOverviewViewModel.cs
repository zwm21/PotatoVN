using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportOverviewViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private AnnualReportMetricViewModel _primaryMetric = new(string.Empty, string.Empty, string.Empty);
    [ObservableProperty] private ObservableCollection<AnnualReportMetricViewModel> _secondaryMetrics = [];
    [ObservableProperty] private ObservableCollection<AnnualReportMonthActivityViewModel> _monthActivity = [];
    [ObservableProperty] private AnnualReportGameViewModel? _topGame;
    [ObservableProperty] private bool _hasTopGame;
    [ObservableProperty] private double _topGameSharePercent;
    [ObservableProperty] private string _topGameShareText = string.Empty;
    [ObservableProperty] private string _qualityText = string.Empty;
    [ObservableProperty] private bool _hasQualityIssues;
    [ObservableProperty] private string _libraryScopeText = string.Empty;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        PrimaryMetric = new AnnualReportMetricViewModel(string.Empty, string.Empty, string.Empty);
        SecondaryMetrics = new ObservableCollection<AnnualReportMetricViewModel>();
        MonthActivity = new ObservableCollection<AnnualReportMonthActivityViewModel>();
        TopGame = null;
        HasTopGame = false;
        TopGameSharePercent = 0;
        TopGameShareText = string.Empty;
        QualityText = string.Empty;
        HasQualityIssues = false;
        LibraryScopeText = "AnnualReportPage_LibraryScopeNote".GetLocalized();
        if (result is null)
            return;

        AnnualReportOverview overview = result.Overview;
        PrimaryMetric = new AnnualReportMetricViewModel(
            "AnnualReportPage_TotalPlayTime".GetLocalized(),
            FormatMinutes(overview.TotalMinutes),
            "AnnualReportPage_ActiveDaysSummary".GetLocalized(overview.ActiveDayCount));
        SecondaryMetrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_PlayedGames".GetLocalized(),
            overview.PlayedGameCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        SecondaryMetrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_ActiveMonths".GetLocalized(),
            overview.ActiveMonthCount.ToString(),
            "AnnualReportPage_MonthsUnit".GetLocalized()));
        SecondaryMetrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_TopGameShare".GetLocalized(),
            overview.ShowTopGame ? FormatPercent(overview.TopGameSharePercent) : "—",
            string.Empty));

        List<ReportMonthStat> months = result.Rhythm.Months.OrderBy(month => month.Month).ToList();
        double maxMinutes = months.Count == 0 ? 0 : months.Max(month => month.Minutes);
        foreach (ReportMonthStat month in months)
        {
            double barHeight = month.Minutes <= 0 ? 3 : 8 + 40 * month.Minutes / maxMinutes;
            MonthActivity.Add(new AnnualReportMonthActivityViewModel(
                month.Month,
                FormatMinutes(month.Minutes),
                barHeight,
                month.Minutes > 0 ? 1 : 0.16));
        }

        if (overview.ShowTopGame && overview.TopGame is not null)
        {
            TopGame = new AnnualReportGameViewModel(overview.TopGame, Context.Navigator);
            HasTopGame = true;
            TopGameSharePercent = overview.TopGameSharePercent;
            TopGameShareText = "AnnualReportPage_TopGameShareSummary".GetLocalized(
                FormatPercent(overview.TopGameSharePercent));
        }

        ReportDataQuality quality = result.Quality;
        int issueCount = quality.InvalidDateRecords + quality.NonPositiveRecords + quality.MergedDateRecords
            + quality.UnknownAddedDateGames + quality.GamesWithoutTags + quality.GamesWithoutDevelopers
            + quality.GamesWithoutEngine + quality.GamesWithoutSources;
        HasQualityIssues = issueCount > 0;
        if (HasQualityIssues)
            QualityText = "AnnualReportPage_QualitySummary".GetLocalized(issueCount);
    }
}
