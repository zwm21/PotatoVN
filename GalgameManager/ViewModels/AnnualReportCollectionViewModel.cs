using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportCollectionViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMetricViewModel> _metrics = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSourceTypes))]
    private ObservableCollection<AnnualReportSourceTypeViewModel> _sourceTypes = [];
    [ObservableProperty] private string _dateQualityText = string.Empty;
    [ObservableProperty] private bool _hasDateQualityIssues;
    [ObservableProperty] private string _snapshotNote = string.Empty;

    public bool HasSourceTypes => SourceTypes.Count > 0;
    public override bool IsEmpty => !IsLoading && ErrorMessage is null && Result?.Collection.CurrentLibraryCount == 0;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        ObservableCollection<AnnualReportMetricViewModel> metrics = [];
        ObservableCollection<AnnualReportSourceTypeViewModel> sourceTypes = [];
        DateQualityText = string.Empty;
        HasDateQualityIssues = false;
        SnapshotNote = "AnnualReportPage_CurrentLibraryNote".GetLocalized();
        if (result is null)
        {
            Metrics = metrics;
            SourceTypes = sourceTypes;
            return;
        }

        AnnualReportCollection collection = result.Collection;
        metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_CurrentLibrary".GetLocalized(),
            collection.CurrentLibraryCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        string addedLabelKey = result.Range?.Kind switch
        {
            AnnualReportRangeKind.LastYear => "AnnualReportPage_AddedInLastYear",
            AnnualReportRangeKind.All => "AnnualReportPage_AddedRecorded",
            _ => "AnnualReportPage_AddedInYear"
        };
        string dateQualityKey = result.Range?.Kind switch
        {
            AnnualReportRangeKind.LastYear => "AnnualReportPage_AddedDateQuality_LastYear",
            AnnualReportRangeKind.All => "AnnualReportPage_AddedDateQuality_All",
            _ => "AnnualReportPage_AddedDateQuality"
        };
        metrics.Add(new AnnualReportMetricViewModel(
            addedLabelKey.GetLocalized(),
            collection.AddedInYearCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_UnknownAddedDate".GetLocalized(),
            collection.UnknownAddedDateCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_MultiSourceGames".GetLocalized(),
            collection.MultiSourceGameCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_GamesWithoutSource".GetLocalized(),
            collection.GamesWithoutSourceCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));

        int maxCount = collection.SourceTypes.DefaultIfEmpty().Max(item => item?.GameCount ?? 0);
        foreach (ReportSourceTypeStat source in collection.SourceTypes)
        {
            sourceTypes.Add(new AnnualReportSourceTypeViewModel(source, Context.Navigator)
            {
                BarValue = maxCount > 0 ? (double)source.GameCount / maxCount * 100 : 0
            });
        }

        Metrics = metrics;
        SourceTypes = sourceTypes;
        DateQualityText = dateQualityKey.GetLocalized(collection.UnknownAddedDateCount);
        HasDateQualityIssues = collection.UnknownAddedDateCount > 0;
        OnPropertyChanged(nameof(IsEmpty));
    }
}
