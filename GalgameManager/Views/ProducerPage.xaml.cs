using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views;

public sealed partial class ProducerPage : Page
{
    public ProducerViewModel ViewModel { get; }

    public ProducerPage()
    {
        ViewModel = App.GetService<ProducerViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }
}
