using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public partial class AnnualReportGameViewModel(ReportGameStat game, IAnnualReportPageNavigator navigator) : ObservableObject
{
    public ReportGameStat Game { get; } = game;
    public string DurationText => AnnualReportSubPageViewModelBase.FormatMinutes(Game.Minutes);
    public string StatusText => Game.Status.GetLocalized();
    public string FirstPlayDateText => Game.FirstPlayDate.ToString("yyyy-MM-dd");
    public string LastPlayDateText => Game.LastPlayDate.ToString("yyyy-MM-dd");

    [RelayCommand]
    private void Open()
    {
        navigator.OpenGame(Game.GameId);
    }
}
