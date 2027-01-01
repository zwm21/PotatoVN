using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Views;

public sealed partial class AnnualReportTastePage : Page
{
    public AnnualReportTasteViewModel ViewModel { get; }

    public AnnualReportTastePage()
    {
        ViewModel = new AnnualReportTasteViewModel();
        InitializeComponent();
        ViewModel.WordCloudCanvas = CloudCanvas;
        ViewModel.WordCloudDefaultColorProbe = WordCloudDefaultBrushProbe;
        ViewModel.WordCloudAccentColorProbe = WordCloudAccentBrushProbe;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ViewModel.OnNavigatedFrom();
        base.OnNavigatedFrom(e);
    }
}
