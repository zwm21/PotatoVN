using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportWorksViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults))]
    private ObservableCollection<AnnualReportGameViewModel> _games = [];
    [ObservableProperty] private ObservableCollection<AnnualReportDurationBucketViewModel> _buckets = [];
    [ObservableProperty] private string _filterSummary = string.Empty;
    [ObservableProperty] private bool _hasFilter;
    [ObservableProperty] private bool _showRanking;
    [ObservableProperty] private string _topThreeShareText = string.Empty;
    [ObservableProperty] private string _topThreeShareValue = "—";
    [ObservableProperty] private string _resultCountText = string.Empty;

    public bool HasResults => Games.Count > 0;

    private List<ReportGameStat> _allGames = [];

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        _allGames = result?.Works.Games.ToList() ?? [];
        SearchText = string.Empty;
        Buckets = new ObservableCollection<AnnualReportDurationBucketViewModel>();
        ShowRanking = result?.Works.ShowRanking ?? false;
        TopThreeShareText = result?.Works.TopThreeSharePercent is { } share
            ? "AnnualReportPage_TopThreeShareSummary".GetLocalized(FormatPercent(share))
            : string.Empty;
        TopThreeShareValue = result?.Works.TopThreeSharePercent is { } percent
            ? FormatPercent(percent)
            : "—";
        if (result is not null)
        {
            int maxCount = result.Works.DurationBuckets.Max(bucket => bucket.GameCount);
            foreach (ReportDurationBucketStat bucket in result.Works.DurationBuckets)
            {
                Buckets.Add(new AnnualReportDurationBucketViewModel(
                    GetBucketLabel(bucket.Bucket),
                    "AnnualReportPage_GamesCount".GetLocalized(bucket.GameCount),
                    maxCount > 0 ? (double)bucket.GameCount / maxCount * 100 : 0));
            }
        }

        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        Context.Navigator.NavigateTo(AnnualReportPage.Works, new AnnualReportSelection());
    }

    private void ApplyFilter()
    {
        IEnumerable<ReportGameStat> query = _allGames;
        List<string> filters = [];

        if (Selection.GameId is { } gameId)
        {
            query = query.Where(game => game.GameId == gameId);
            filters.Add("AnnualReportPage_FilterGame".GetLocalized());
        }

        if (Selection.Month is { } month)
        {
            query = query.Where(game => game.PlayDays.Any(day => day.Date.Month == month));
            filters.Add("AnnualReportPage_FilterMonth".GetLocalized(month));
        }

        if (!string.IsNullOrWhiteSpace(Selection.Tag))
        {
            query = query.Where(game => game.Tags.Contains(Selection.Tag, StringComparer.OrdinalIgnoreCase));
            filters.Add("AnnualReportPage_FilterTag".GetLocalized(Selection.Tag));
        }

        if (!string.IsNullOrWhiteSpace(Selection.Developer))
        {
            query = query.Where(game => game.Developers.Contains(Selection.Developer, StringComparer.OrdinalIgnoreCase));
            filters.Add("AnnualReportPage_FilterDeveloper".GetLocalized(Selection.Developer));
        }

        if (!string.IsNullOrWhiteSpace(Selection.Engine))
        {
            query = query.Where(game => string.Equals(game.Engine, Selection.Engine, StringComparison.OrdinalIgnoreCase));
            filters.Add("AnnualReportPage_FilterEngine".GetLocalized(Selection.Engine));
        }

        if (Selection.SourceType is { } sourceType)
        {
            query = query.Where(game => game.Sources.Any(source => source.SourceType == sourceType));
            filters.Add("AnnualReportPage_FilterSource".GetLocalized(sourceType.GetLocalized()));
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
            query = query.Where(game => game.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase));

        List<ReportGameStat> filtered = query.ToList();
        Games = new ObservableCollection<AnnualReportGameViewModel>(
            filtered.Select(game => new AnnualReportGameViewModel(game, Context.Navigator)));
        FilterSummary = string.Join(" · ", filters);
        HasFilter = filters.Count > 0 || !string.IsNullOrWhiteSpace(SearchText);
        ShowRanking = filtered.Count >= 3;
        ResultCountText = "AnnualReportPage_ResultCount".GetLocalized(filtered.Count);
    }

    private static string GetBucketLabel(ReportDurationBucket bucket)
    {
        string key = bucket switch
        {
            ReportDurationBucket.UnderTwoHours => "AnnualReportPage_DurationUnderTwoHours",
            ReportDurationBucket.TwoToTenHours => "AnnualReportPage_DurationTwoToTenHours",
            ReportDurationBucket.TenToThirtyHours => "AnnualReportPage_DurationTenToThirtyHours",
            ReportDurationBucket.ThirtyPlusHours => "AnnualReportPage_DurationThirtyPlusHours",
            _ => "AnnualReportPage_DurationUnderTwoHours"
        };
        return key.GetLocalized();
    }
}
