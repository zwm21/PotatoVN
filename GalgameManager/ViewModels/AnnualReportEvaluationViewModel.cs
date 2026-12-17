using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportEvaluationViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMetricViewModel> _metrics = [];
    [ObservableProperty] private ObservableCollection<AnnualReportRatingViewModel> _ratings = [];
    [ObservableProperty] private ObservableCollection<AnnualReportStatusViewModel> _statuses = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRatedGames))]
    private ObservableCollection<AnnualReportGameViewModel> _ratedGames = [];
    [ObservableProperty] private string _metadataNote = string.Empty;

    public bool HasRatedGames => RatedGames.Count > 0;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Metrics = new ObservableCollection<AnnualReportMetricViewModel>();
        Ratings = new ObservableCollection<AnnualReportRatingViewModel>();
        Statuses = new ObservableCollection<AnnualReportStatusViewModel>();
        RatedGames = new ObservableCollection<AnnualReportGameViewModel>();
        MetadataNote = "AnnualReportPage_CurrentMetadataNote".GetLocalized();
        if (result is null)
            return;

        AnnualReportEvaluation evaluation = result.Evaluation;
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_RatedGames".GetLocalized(),
            evaluation.RatedGameCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_AverageRating".GetLocalized(),
            evaluation.AverageRating?.ToString("0.#") ?? "—",
            string.Empty));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_RatingCoverage".GetLocalized(),
            FormatPercent(evaluation.RatingCoveragePercent),
            string.Empty));

        int maxRatingCount = evaluation.Ratings.DefaultIfEmpty().Max(item => item?.GameCount ?? 0);
        foreach (ReportRatingStat rating in evaluation.Ratings)
        {
            Ratings.Add(new AnnualReportRatingViewModel(
                rating.Rating,
                "AnnualReportPage_GamesCount".GetLocalized(rating.GameCount),
                maxRatingCount > 0 ? (double)rating.GameCount / maxRatingCount * 100 : 0));
        }

        int maxStatusCount = evaluation.Statuses.DefaultIfEmpty().Max(item => item?.GameCount ?? 0);
        foreach (ReportStatusStat status in evaluation.Statuses)
        {
            Statuses.Add(new AnnualReportStatusViewModel(
                status.Status,
                status.Status.GetLocalized(),
                "AnnualReportPage_GamesCount".GetLocalized(status.GameCount),
                maxStatusCount > 0 ? (double)status.GameCount / maxStatusCount * 100 : 0));
        }

        foreach (ReportGameStat game in evaluation.RatedGames)
            RatedGames.Add(new AnnualReportGameViewModel(game, Context.Navigator));
    }
}
