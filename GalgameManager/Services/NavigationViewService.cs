using System.Diagnostics.CodeAnalysis;

using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.ViewModels;

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Services;

public class NavigationViewService : INavigationViewService
{
    private readonly INavigationService _navigationService;

    private readonly IPageService _pageService;

    private readonly Func<INavigationBackHandler?>? _backHandlerResolver;

    private NavigationView? _navigationView;

    private INavigationBackHandler? _currentBackHandler;

    private bool _isListeningNavigation;

    public event EventHandler? CanGoBackChanged;

    public bool CanGoBack => ResolveCurrentBackHandler()?.CanGoBack == true || _navigationService.CanGoBack;

    public NavigationViewService(INavigationService navigationService, IPageService pageService)
        : this(navigationService, pageService, null)
    {
    }

    internal NavigationViewService(INavigationService navigationService, IPageService pageService,
        Func<INavigationBackHandler?>? backHandlerResolver)
    {
        _navigationService = navigationService;
        _pageService = pageService;
        _backHandlerResolver = backHandlerResolver;
    }

    [MemberNotNull(nameof(_navigationView))]
    public void Initialize(NavigationView navigationView)
    {
        _navigationView = navigationView;
        _navigationView.BackRequested += OnBackRequested;
        _navigationView.ItemInvoked += OnItemInvoked;
        AttachNavigationEvents();
    }

    internal void AttachNavigationEvents()
    {
        if (!_isListeningNavigation)
        {
            _navigationService.Navigated += OnFrameNavigated;
            _isListeningNavigation = true;
        }
        AttachBackHandler(ResolveCurrentBackHandler());
        CanGoBackChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UnregisterEvents()
    {
        if (_navigationView != null)
        {
            _navigationView.BackRequested -= OnBackRequested;
            _navigationView.ItemInvoked -= OnItemInvoked;
        }

        if (_isListeningNavigation)
        {
            _navigationService.Navigated -= OnFrameNavigated;
            _isListeningNavigation = false;
        }

        AttachBackHandler(null);
    }

    public NavigationViewItem? GetSelectedItem(Type pageType)
    {
        if (_navigationView != null)
        {
            return GetSelectedItem(_navigationView.MenuItems, pageType) ?? GetSelectedItem(_navigationView.FooterMenuItems, pageType);
        }

        return null;
    }

    public bool GoBack()
    {
        INavigationBackHandler? handler = ResolveCurrentBackHandler();
        if (handler is { CanGoBack: true } && handler.TryGoBack())
            return true;

        return _navigationService.GoBack();
    }

    private void OnBackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args) => GoBack();

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        AttachBackHandler(ResolveCurrentBackHandler());
        CanGoBackChanged?.Invoke(this, EventArgs.Empty);
    }

    private INavigationBackHandler? ResolveCurrentBackHandler()
    {
        if (_backHandlerResolver != null)
            return _backHandlerResolver();

        object? content = _navigationService.Frame?.Content;
        if (content is INavigationBackHandler pageHandler)
            return pageHandler;
        if (content is Page { DataContext: INavigationBackHandler dcHandler })
            return dcHandler;
        return _navigationService.Frame?.GetPageViewModel() as INavigationBackHandler;
    }

    private void AttachBackHandler(INavigationBackHandler? handler)
    {
        if (ReferenceEquals(_currentBackHandler, handler))
            return;

        if (_currentBackHandler != null)
            _currentBackHandler.CanGoBackChanged -= OnHandlerCanGoBackChanged;

        _currentBackHandler = handler;

        if (_currentBackHandler != null)
            _currentBackHandler.CanGoBackChanged += OnHandlerCanGoBackChanged;
    }

    private void OnHandlerCanGoBackChanged(object? sender, EventArgs e) =>
        CanGoBackChanged?.Invoke(this, EventArgs.Empty);

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.IsSettingsInvoked)
        {
            NavigateTopLevel(typeof(SettingsViewModel).FullName!);
        }
        else
        {
            var selectedItem = args.InvokedItemContainer as NavigationViewItem;

            if (selectedItem?.GetValue(NavigationHelper.NavigateToProperty) is string pageKey)
            {
                NavigateTopLevel(pageKey);
            }
        }
    }

    private void NavigateTopLevel(string pageKey)
    {
        if (_navigationService is NavigationService navigationService)
            navigationService.NavigateTo(pageKey, null, false, string.Empty, new SuppressNavigationTransitionInfo());
        else
            _navigationService.NavigateTo(pageKey);
    }

    private NavigationViewItem? GetSelectedItem(IEnumerable<object> menuItems, Type pageType)
    {
        foreach (var item in menuItems.OfType<NavigationViewItem>())
        {
            if (IsMenuItemForPageType(item, pageType))
            {
                return item;
            }

            var selectedChild = GetSelectedItem(item.MenuItems, pageType);
            if (selectedChild != null)
            {
                return selectedChild;
            }
        }

        return null;
    }

    private bool IsMenuItemForPageType(NavigationViewItem menuItem, Type sourcePageType)
    {
        if (menuItem.GetValue(NavigationHelper.NavigateToProperty) is string pageKey)
        {
            return _pageService.GetPageType(pageKey) == sourcePageType;
        }

        return false;
    }
}
