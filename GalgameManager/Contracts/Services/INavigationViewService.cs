using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Contracts.Services;

public interface INavigationViewService
{
    bool CanGoBack { get; }

    event EventHandler? CanGoBackChanged;

    void Initialize(NavigationView navigationView);

    void UnregisterEvents();

    NavigationViewItem? GetSelectedItem(Type pageType);

    bool GoBack();
}
