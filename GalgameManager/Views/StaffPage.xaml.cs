using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GalgameManager.Views;

public sealed partial class StaffPage : Page
{
    private StaffGame? _currentContextGame;
    private StaffExternalGameWork? _currentContextOtherWork;
    private Border? _currentContextPlaceholder;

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

    private void OtherWorkButton_OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StaffExternalGameWork { IsInLibrary: false } item } element)
            return;
        _currentContextOtherWork = item;
        _currentContextPlaceholder = FindPlaceholderBorder(element);
        AddOtherWorkVirtualGameMenuItem.Visibility =
            item.CanAddAsVirtualGame ? Visibility.Visible : Visibility.Collapsed;
        ReloadOtherWorkCoverFlyout.ShowAt(element, e.GetPosition(element));
    }

    private void AddOtherWorkVirtualGameFlyout_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentContextOtherWork is null) return;
        StaffExternalGameWork target = _currentContextOtherWork;
        _currentContextOtherWork = null;
        _currentContextPlaceholder = null;
        ViewModel.AddOtherWorkAsVirtualGameCommand.Execute(target);
    }

    private void ReloadOtherWorkCoverFlyout_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentContextOtherWork is null) return;
        StaffExternalGameWork target = _currentContextOtherWork;
        if (_currentContextPlaceholder is not null)
            _currentContextPlaceholder.Visibility = Visibility.Visible;
        _currentContextOtherWork = null;
        _currentContextPlaceholder = null;
        ViewModel.ReloadOtherWorkCoverCommand.Execute(target);
    }

    private void CoverImage_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image { Source: BitmapImage { PixelWidth: > 0 } })
            SetPlaceholderVisibility(sender, Visibility.Collapsed);
    }

    private void CoverImage_ImageOpened(object sender, RoutedEventArgs e) =>
        SetPlaceholderVisibility(sender, Visibility.Collapsed);

    private void CoverImage_ImageFailed(object sender, ExceptionRoutedEventArgs e) =>
        SetPlaceholderVisibility(sender, Visibility.Visible);

    private static void SetPlaceholderVisibility(object sender, Visibility visibility)
    {
        if (sender is not Image { Parent: Grid grid }) return;
        foreach (UIElement child in grid.Children)
        {
            if (child is Border { Tag: "Placeholder" } placeholder)
                placeholder.Visibility = visibility;
        }
    }

    private static Border? FindPlaceholderBorder(FrameworkElement root)
    {
        if (root is Button { Content: StackPanel { Children: { Count: > 0 } children } } &&
            children[0] is Grid grid)
        {
            foreach (UIElement child in grid.Children)
            {
                if (child is Border { Tag: "Placeholder" } placeholder)
                    return placeholder;
            }
        }
        return null;
    }
}
