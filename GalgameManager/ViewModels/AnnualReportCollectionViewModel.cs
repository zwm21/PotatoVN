using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportCollectionViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportMetricViewModel> _metrics = [];
    [ObservableProperty] private ObservableCollection<AnnualReportSourceTypeViewModel> _sourceTypes = [];
    [ObservableProperty] private string _dateQualityText = string.Empty;
    [ObservableProperty] private bool _hasDateQualityIssues;
    [ObservableProperty] private string _snapshotNote = string.Empty;

    public override bool IsEmpty => !IsLoading && ErrorMessage is null && Result?.Collection.CurrentLibraryCount == 0;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Metrics = new ObservableCollection<AnnualReportMetricViewModel>();
        SourceTypes = new ObservableCollection<AnnualReportSourceTypeViewModel>();
        DateQualityText = string.Empty;
        HasDateQualityIssues = false;
        SnapshotNote = "AnnualReportPage_CurrentLibraryNote".GetLocalized();
        if (result is null)
            return;

        AnnualReportCollection collection = result.Collection;
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_CurrentLibrary".GetLocalized(),
            collection.CurrentLibraryCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_AddedInYear".GetLocalized(),
            collection.AddedInYearCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_UnknownAddedDate".GetLocalized(),
            collection.UnknownAddedDateCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_MultiSourceGames".GetLocalized(),
            collection.MultiSourceGameCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));
        Metrics.Add(new AnnualReportMetricViewModel(
            "AnnualReportPage_GamesWithoutSource".GetLocalized(),
            collection.GamesWithoutSourceCount.ToString(),
            "AnnualReportPage_GamesUnit".GetLocalized()));

        int maxCount = collection.SourceTypes.DefaultIfEmpty().Max(item => item?.GameCount ?? 0);
        foreach (ReportSourceTypeStat source in collection.SourceTypes)
        {
            SourceTypes.Add(new AnnualReportSourceTypeViewModel(source, Context.Navigator)
            {
                BarValue = maxCount > 0 ? (double)source.GameCount / maxCount * 100 : 0
            });
        }

        DateQualityText = "AnnualReportPage_AddedDateQuality".GetLocalized(collection.UnknownAddedDateCount);
        HasDateQualityIssues = collection.UnknownAddedDateCount > 0;
        OnPropertyChanged(nameof(IsEmpty));
    }
}
