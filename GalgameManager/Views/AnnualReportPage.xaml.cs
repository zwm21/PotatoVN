using System.ComponentModel;
using GalgameManager.ViewModels;

using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views;

public sealed partial class AnnualReportPage : Page
{
    public AnnualReportViewModel ViewModel
    {
        get;
    }

    public AnnualReportPage()
    {
        ViewModel = App.GetService<AnnualReportViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        ViewModel.ContentFrame = ContentFrame;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += (_, _) => SyncSelectorBarSelection(ViewModel.SelectedTabIndex);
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

    private void YearComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: int year })
            ViewModel.SelectedYear = year;
    }
}
