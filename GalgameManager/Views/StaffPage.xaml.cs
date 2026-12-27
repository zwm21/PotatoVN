using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GalgameManager.Views;

public sealed partial class StaffPage : Page
{
    private StaffGame? _currentContextGame;

    public StaffViewModel ViewModel
    {
        get;
    }

    public StaffPage()
    {
        ViewModel = App.GetService<StaffViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    private void GameButton_OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StaffLocalWorkItem item })
            _currentContextGame = item.StaffGame;
    }

    private void DeleteGameFlyout_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentContextGame is null) return;
        ViewModel.DeleteGameCommand.Execute(_currentContextGame);
        _currentContextGame = null;
    }
}
