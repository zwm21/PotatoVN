using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GalgameManager.Views;

public sealed partial class CategoryPage : Page
{
    public CategoryViewModel ViewModel
    {
        get;
    }

    private readonly HorizontalSelectionIndicator _selectionIndicator;
    private ObservableCollection<CategoryGroup>? _subscribedGroups;

    public CategoryPage()
    {
        ViewModel = App.GetService<CategoryViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        AutomationProperties.SetAutomationId(CategoryNavView, "CategoryGroupNavigation");
        _selectionIndicator = new HorizontalSelectionIndicator(
            CategorySelectionIndicatorHost,
            ResolveSelectedCategoryItem,
            () => CategorySelectionIndicatorBrushProbe.Fill,
            horizontalInset: 4,
            bottomInset: 4,
            pillHeight: 3);
        CategoryNavView.SelectionChanged += CategoryNavView_SelectionChanged;
        CategoryNavView.ItemInvoked += CategoryNavView_ItemInvoked;
        CategoryNavView.SizeChanged += CategoryNavView_SizeChanged;
        CategoryNavView.ActualThemeChanged += CategoryNavView_ActualThemeChanged;
        Loaded += CategoryPage_Loaded;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        SubscribeCategoryGroups(ViewModel.CategoryGroups);
    }

    private FrameworkElement? ResolveSelectedCategoryItem()
    {
        if (ViewModel.SelectedCategoryGroup is not { } group) return null;
        return CategoryNavView.ContainerFromMenuItem(group) as NavigationViewItem;
    }

    private void CategoryNavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        _selectionIndicator.SyncTo(args.InvokedItemContainer as FrameworkElement, animate: true);
    }

    private void CategoryNavView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _selectionIndicator.RequestSync();
    }

    private void CategoryNavView_ActualThemeChanged(FrameworkElement sender, object args)
    {
        _selectionIndicator.RefreshTheme();
    }

    private void CategoryPage_Loaded(object sender, RoutedEventArgs e)
    {
        _selectionIndicator.Sync(animate: false);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CategoryViewModel.CategoryGroups))
        {
            SubscribeCategoryGroups(ViewModel.CategoryGroups);
            _selectionIndicator.RequestSync();
        }
        else if (e.PropertyName == nameof(CategoryViewModel.SelectedCategoryGroup))
        {
            _selectionIndicator.RequestSync();
        }
    }

    private void SubscribeCategoryGroups(ObservableCollection<CategoryGroup> groups)
    {
        if (ReferenceEquals(_subscribedGroups, groups)) return;
        if (_subscribedGroups is not null)
            _subscribedGroups.CollectionChanged -= CategoryGroups_CollectionChanged;
        _subscribedGroups = groups;
        groups.CollectionChanged += CategoryGroups_CollectionChanged;
    }

    private void CategoryGroups_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _selectionIndicator.RequestSync();
    }

    private void CategoryGroupItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: CategoryGroup group } element) return;

        DependencyObject? parent = element;
        while (parent is not null and not NavigationViewItem)
            parent = VisualTreeHelper.GetParent(parent);
        if (parent is not NavigationViewItem item) return;

        AutomationProperties.SetAutomationId(item, $"CategoryGroup_{(int)group.Type}_{group.Id:N}");
        AutomationProperties.SetName(item, group.Name);
        if (ReferenceEquals(group, ViewModel.SelectedCategoryGroup))
            _selectionIndicator.RequestSync();
    }

    private void CategoryItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button button) UpdateCategoryAutomationProperties(button, button.DataContext);
    }

    private void CategoryItem_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is Button button) UpdateCategoryAutomationProperties(button, args.NewValue);
    }

    private static void UpdateCategoryAutomationProperties(Button button, object? dataContext)
    {
        if (dataContext is not Category category) return;
        AutomationProperties.SetAutomationId(button, $"Category_{category.Id:N}");
    }

    private void CategoryNavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not CategoryGroup group)
        {
            _selectionIndicator.Sync(animate: false);
            return;
        }
        _selectionIndicator.SyncTo(CategoryNavView.ContainerFromMenuItem(group) as FrameworkElement, animate: true);
        AutomationProperties.SetAutomationId(CategoryItemsScrollViewer, $"CategoryItems_{group.Id:N}");
        AutomationProperties.SetName(CategoryItemsScrollViewer, group.Name);
    }
}
