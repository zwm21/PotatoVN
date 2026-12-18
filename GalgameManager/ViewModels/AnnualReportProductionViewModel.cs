using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportProductionViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDevelopers))]
    private ObservableCollection<AnnualReportProductionItemViewModel> _developers = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEngines))]
    private ObservableCollection<AnnualReportProductionItemViewModel> _engines = [];
    [ObservableProperty] private string _unknownDevelopersText = string.Empty;
    [ObservableProperty] private string _unknownEnginesText = string.Empty;
    [ObservableProperty] private string _metadataNote = string.Empty;

    public bool HasDevelopers => Developers.Count > 0;
    public bool HasEngines => Engines.Count > 0;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        ObservableCollection<AnnualReportProductionItemViewModel> developers = [];
        ObservableCollection<AnnualReportProductionItemViewModel> engines = [];
        UnknownDevelopersText = string.Empty;
        UnknownEnginesText = string.Empty;
        MetadataNote = "AnnualReportPage_CurrentMetadataNote".GetLocalized();
        if (result is null)
        {
            Developers = developers;
            Engines = engines;
            return;
        }

        int maxDeveloperCount = result.Production.Developers.DefaultIfEmpty().Max(item => item?.GameCount ?? 0);
        foreach (ReportProductionStat developer in result.Production.Developers)
        {
            developers.Add(new AnnualReportProductionItemViewModel(
                developer,
                new AnnualReportSelection { Developer = developer.Name },
                Context.Navigator)
            {
                BarValue = maxDeveloperCount > 0 ? (double)developer.GameCount / maxDeveloperCount * 100 : 0
            });
        }

        int maxEngineCount = result.Production.Engines.DefaultIfEmpty().Max(item => item?.GameCount ?? 0);
        foreach (ReportProductionStat engine in result.Production.Engines)
        {
            engines.Add(new AnnualReportProductionItemViewModel(
                engine,
                new AnnualReportSelection { Engine = engine.Name },
                Context.Navigator)
            {
                BarValue = maxEngineCount > 0 ? (double)engine.GameCount / maxEngineCount * 100 : 0
            });
        }

        Developers = developers;
        Engines = engines;
        UnknownDevelopersText = "AnnualReportPage_UnknownDevelopers".GetLocalized(
            result.Production.UnknownDeveloperGameCount);
        UnknownEnginesText = "AnnualReportPage_UnknownEngines".GetLocalized(
            result.Production.UnknownEngineGameCount);
    }
}
