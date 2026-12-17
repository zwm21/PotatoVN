using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Views;

public sealed partial class AnnualReportRhythmPage : Page
{
    public AnnualReportRhythmViewModel ViewModel { get; }

    public AnnualReportRhythmPage()
    {
        ViewModel = new AnnualReportRhythmViewModel();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }

    private void Month_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is Button { DataContext: AnnualReportMonthViewModel month })
            ViewModel.SelectedMonth = month;
    }
}
