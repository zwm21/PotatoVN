using System;
using System.Windows.Input;
using GalgameManager.Models;
using GalgameManager.Models.Sources;

namespace GalgameManager.Contracts.ViewModels;

public enum AnnualReportPage
{
    Overview = 1,
    Rhythm = 2,
    Works = 3,
    Taste = 4,
    Production = 5,
    Collection = 6,
    Evaluation = 7
}

public sealed record AnnualReportSelection
{
    public Guid? GameId { get; init; }
    public int? Month { get; init; }
    public string? Tag { get; init; }
    public string? Developer { get; init; }
    public string? Engine { get; init; }
    public GalgameSourceType? SourceType { get; init; }
}

public interface IAnnualReportPageNavigator
{
    void NavigateTo(AnnualReportPage page, AnnualReportSelection? selection = null);
    void OpenGame(Guid gameId);
    void SetHeaderAction(ICommand? command);
    void SetWordCloudToggle(bool isVisible, bool isOn, Action<bool> onChanged);
    void ClearWordCloudToggle();
}

public sealed record AnnualReportPageContext(
    AnnualReportResult? Result,
    bool IsLoading,
    string? ErrorMessage,
    AnnualReportSelection Selection,
    IAnnualReportPageNavigator Navigator);
