using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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

    private void MonthChartHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ViewModel.UpdateChartMaxBarHeight(e.NewSize.Height - 40);
    }
}
