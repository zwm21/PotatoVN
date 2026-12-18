using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportOverviewViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMetricViewModel> _metrics = [];
    [ObservableProperty] private string _activeDaysSummary = string.Empty;
    [ObservableProperty] private ObservableCollection<AnnualReportMonthActivityViewModel> _monthActivity = [];
    [ObservableProperty] private AnnualReportGameViewModel? _topGame;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthCardColumnSpan))]
    private bool _hasTopGame;
    [ObservableProperty] private double _topGameSharePercent;
    [ObservableProperty] private string _topGameShareText = string.Empty;
    [ObservableProperty] private string _qualityText = string.Empty;
    [ObservableProperty] private bool _hasQualityIssues;
    [ObservableProperty] private string _libraryScopeText = string.Empty;

    public int MonthCardColumnSpan => HasTopGame ? 1 : 2;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Metrics = new ObservableCollection<AnnualReportMetricViewModel>();
        ActiveDaysSummary = string.Empty;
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
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_TotalPlayTime".GetLocalized(),
            FormatMinutes(overview.TotalMinutes),
            string.Empty));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_PlayedGames".GetLocalized(),
            overview.PlayedGameCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_ActiveMonths".GetLocalized(),
            overview.ActiveMonthCount.ToString(),
            "AnnualReportPage_MonthsUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_TopGameShare".GetLocalized(),
            overview.ShowTopGame ? FormatPercent(overview.TopGameSharePercent) : "—",
            string.Empty));
        ActiveDaysSummary = "AnnualReportPage_ActiveDaysSummary".GetLocalized(overview.ActiveDayCount);

        List<ReportMonthStat> months = result.Rhythm.Months.OrderBy(month => month.Month).ToList();
        double maxMinutes = months.Count == 0 ? 0 : months.Max(month => month.Minutes);
        foreach (ReportMonthStat month in months)
        {
            double barHeight = month.Minutes <= 0 || maxMinutes <= 0
                ? 4
                : 12 + 84 * month.Minutes / maxMinutes;
            string minutesText = FormatMinutes(month.Minutes);
            string monthLabel = "AnnualReportPage_FilterMonth".GetLocalized(month.Month);
            MonthActivity.Add(new AnnualReportMonthActivityViewModel(
                month.Month,
                minutesText,
                $"{monthLabel} · {minutesText}",
                barHeight,
                month.Minutes > 0));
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
