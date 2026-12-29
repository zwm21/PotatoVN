using GalgameManager.Contracts.Services;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using CommunityToolkit.WinUI.Animations;

namespace GalgameManager.Views;

public sealed partial class GalgameCharacterPage : Page
{
    private CharacterAppearanceItem? _currentContextAppearance;

    public GalgameCharacterViewModel ViewModel
    {
        get;
    }

    public GalgameCharacterPage()
    {
        ViewModel = App.GetService<GalgameCharacterViewModel>();
        InitializeComponent();
        //由于某种奇怪的Bug，直接在DetailImage处指定animations:Connected.Key=“galgameItem”没有动画效果
        //所以采用这种写法
        this.RegisterElementForConnectedAnimation("galgameCharacter", DetailImage, 
            new []{InfoPanel}); 
        this.AttachAnchorElementForConnectedAnimation(InfoPanel, DetailImage);
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        if (e.SourcePageType == typeof(HomePage))
        {
            var navigationService = App.GetService<INavigationService>();

            if (ViewModel.Character != null)
            {
                navigationService.SetListDataItemForNextConnectedAnimation(ViewModel.Character);
            }
        }
    }

    private void AppearanceButton_OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CharacterAppearanceItem { CanAddAsVirtualGame: true } item } element)
            return;
        _currentContextAppearance = item;
        AppearanceFlyout.ShowAt(element, e.GetPosition(element));
    }

    private void AddAppearanceVirtualGameFlyout_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentContextAppearance is null) return;
        CharacterAppearanceItem target = _currentContextAppearance;
        _currentContextAppearance = null;
        ViewModel.AddAppearanceAsVirtualGameCommand.Execute(target);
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
}
