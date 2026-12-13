using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.ViewModels;

public abstract partial class AnnualReportSubPageViewModelBase : ObservableObject, INavigationAware
{
    [ObservableProperty] private AnnualReportResult? _result;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _errorMessage;

    protected AnnualReportPageContext Context { get; private set; } = null!;

    public AnnualReportSelection Selection => Context.Selection;
    public bool HasData => Result?.Overview.HasData == true;
    public virtual bool IsEmpty => !IsLoading && ErrorMessage is null && !HasData;

    public virtual void OnNavigatedTo(object parameter)
    {
        Context = (AnnualReportPageContext)parameter;
        Result = Context.Result;
        IsLoading = Context.IsLoading;
        ErrorMessage = Context.ErrorMessage;
        ApplyResult(Result);
    }

    public virtual void OnNavigatedFrom()
    {
    }

    protected virtual void ApplyResult(AnnualReportResult? result)
    {
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(IsEmpty));
    }

    public static string FormatMinutes(long minutes)
    {
        if (minutes <= 0)
            return "AnnualReportPage_ZeroMinutes".GetLocalized();
        long hours = minutes / 60;
        long remainingMinutes = minutes % 60;
        if (hours == 0)
            return "AnnualReportPage_MinutesOnly".GetLocalized(remainingMinutes);
        return remainingMinutes == 0
            ? "AnnualReportPage_HoursOnly".GetLocalized(hours)
            : "AnnualReportPage_HoursMinutes".GetLocalized(hours, remainingMinutes);
    }

    protected static string FormatPercent(double value)
    {
        return $"{value.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture)}%";
    }
}
