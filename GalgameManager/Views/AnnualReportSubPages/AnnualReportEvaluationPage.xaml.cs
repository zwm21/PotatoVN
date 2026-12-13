using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Views;

public sealed partial class AnnualReportEvaluationPage : Page
{
    public AnnualReportEvaluationViewModel ViewModel { get; }

    public AnnualReportEvaluationPage()
    {
        ViewModel = new AnnualReportEvaluationViewModel();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }
}
