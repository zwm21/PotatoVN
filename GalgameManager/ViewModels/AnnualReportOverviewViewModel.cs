using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportOverviewViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMetricViewModel> _metrics = [];
    [ObservableProperty] private AnnualReportGameViewModel? _topGame;
    [ObservableProperty] private bool _hasTopGame;
    [ObservableProperty] private string _topGameShareText = string.Empty;
    [ObservableProperty] private string _qualityText = string.Empty;
    [ObservableProperty] private bool _hasQualityIssues;
    [ObservableProperty] private string _yearText = string.Empty;
    [ObservableProperty] private string _libraryScopeText = string.Empty;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Metrics = new ObservableCollection<AnnualReportMetricViewModel>();
        TopGame = null;
        HasTopGame = false;
        TopGameShareText = string.Empty;
        QualityText = string.Empty;
        HasQualityIssues = false;
        YearText = string.Empty;
        LibraryScopeText = "AnnualReportPage_LibraryScopeNote".GetLocalized();
        if (result is null)
            return;

        AnnualReportOverview overview = result.Overview;
        YearText = "AnnualReportPage_YearSummary".GetLocalized(result.Year);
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

        if (overview.ShowTopGame && overview.TopGame is not null)
        {
            TopGame = new AnnualReportGameViewModel(overview.TopGame, Context.Navigator);
            HasTopGame = true;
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
