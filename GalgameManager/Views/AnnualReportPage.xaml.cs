using System.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.ViewModels;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views;

public sealed partial class AnnualReportPage : Page
{
    public AnnualReportViewModel ViewModel
    {
        get;
    }

    private readonly HorizontalSelectionIndicator _selectionIndicator;

    public AnnualReportPage()
    {
        ViewModel = App.GetService<AnnualReportViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        ViewModel.ContentFrame = ContentFrame;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        _selectionIndicator = new HorizontalSelectionIndicator(
            SelectionIndicatorHost,
            ResolveSelectedTabItem,
            () => SelectionIndicatorBrushProbe.Fill,
            pillWidth: 16,
            pillHeight: 3,
            bottomInset: 0);
        TabSelectorBar.SelectionChanged += TabSelectorBar_SelectionChanged;
        TabSelectorBar.SizeChanged += TabSelectorBar_SizeChanged;
        Loaded += AnnualReportPage_Loaded;
    }

    private FrameworkElement? ResolveSelectedTabItem()
    {
        if (TabSelectorBar.SelectedItem is FrameworkElement selected) return selected;
        int index = ViewModel.SelectedTabIndex;
        return index >= 0 && index < TabSelectorBar.Items.Count
            ? TabSelectorBar.Items[index] as FrameworkElement
            : null;
    }

    private void TabSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        _selectionIndicator.Sync(animate: true);
    }

    private void TabSelectorBar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _selectionIndicator.RequestSync();
    }

    private void AnnualReportPage_Loaded(object sender, RoutedEventArgs e)
    {
        SyncSelectorBarSelection(ViewModel.SelectedTabIndex);
        _selectionIndicator.Sync(animate: false);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AnnualReportViewModel.SelectedTabIndex))
            SyncSelectorBarSelection(ViewModel.SelectedTabIndex);
    }

    private void SyncSelectorBarSelection(int index)
    {
        if (index < 0 || index >= TabSelectorBar.Items.Count)
            return;
        SelectorBarItem target = TabSelectorBar.Items[index];
        if (!ReferenceEquals(TabSelectorBar.SelectedItem, target))
            TabSelectorBar.SelectedItem = target;
    }

    private void RangeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: AnnualReportRangeOption option })
            ViewModel.SelectedRange = option;
    }
}
