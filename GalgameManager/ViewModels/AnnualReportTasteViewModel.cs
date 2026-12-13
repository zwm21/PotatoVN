using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportTasteViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportTagViewModel> _tags = [];
    [ObservableProperty] private ObservableCollection<AnnualReportTagPairViewModel> _tagPairs = [];
    [ObservableProperty] private bool _hasTagPairs;
    [ObservableProperty] private string _untaggedText = string.Empty;
    [ObservableProperty] private string _metadataNote = string.Empty;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Tags = new ObservableCollection<AnnualReportTagViewModel>();
        TagPairs = new ObservableCollection<AnnualReportTagPairViewModel>();
        HasTagPairs = false;
        UntaggedText = string.Empty;
        MetadataNote = "AnnualReportPage_CurrentMetadataNote".GetLocalized();
        if (result is null)
            return;

        int maxCount = result.Taste.Tags.DefaultIfEmpty().Max(tag => tag?.GameCount ?? 0);
        foreach (ReportTagStat tag in result.Taste.Tags)
        {
            Tags.Add(new AnnualReportTagViewModel(tag, Context.Navigator)
            {
                BarValue = maxCount > 0 ? (double)tag.GameCount / maxCount * 100 : 0
            });
        }

        foreach (ReportTagPairStat pair in result.Taste.TagPairs.Take(12))
        {
            TagPairs.Add(new AnnualReportTagPairViewModel(
                pair.TagA,
                pair.TagB,
                "AnnualReportPage_GamesCount".GetLocalized(pair.GameCount)));
        }

        UntaggedText = "AnnualReportPage_UntaggedGames".GetLocalized(result.Taste.UntaggedGameCount);
        HasTagPairs = TagPairs.Count > 0;
    }
}
