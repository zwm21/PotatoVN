using GalgameManager.Helpers;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views;

public sealed partial class CharactersPage : Page
{
    public CharactersViewModel ViewModel { get; }

    public CharactersPage()
    {
        ViewModel = App.GetService<CharactersViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    private void TabSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (ViewModel is null || sender.SelectedItem is null) return;
        ViewModel.SelectedTabIndex = ReferenceEquals(sender.SelectedItem, BirthdaysTab) ? 1 : 0;
    }

    private void BirthdayScopeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (ViewModel is null || sender.SelectedItem is null) return;
        if (ReferenceEquals(sender.SelectedItem, ScopeCharactersItem))
            ViewModel.BirthdayScope = BirthdayScope.Characters;
        else if (ReferenceEquals(sender.SelectedItem, ScopeStaffItem))
            ViewModel.BirthdayScope = BirthdayScope.Staff;
        else
            ViewModel.BirthdayScope = BirthdayScope.All;
    }

    private void CharacterGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is AggregatedCharacterItem item)
            ViewModel.OpenCharacterCommand.Execute(item);
    }
}
