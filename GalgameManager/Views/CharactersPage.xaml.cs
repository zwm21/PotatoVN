using GalgameManager.Helpers;
using GalgameManager.ViewModels;
using GalgameManager.Views.Dialog;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GalgameManager.Views;

public sealed partial class CharactersPage : Page
{
    public CharactersViewModel ViewModel { get; }
    private AggregatedCharacterItem? _contextCharacter;
    private BirthdayEntryItem? _contextBirthdayEntry;

    public CharactersPage()
    {
        ViewModel = App.GetService<CharactersViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        Loaded += CharactersPage_Loaded;
    }

    private void CharactersPage_Loaded(object sender, RoutedEventArgs e)
    {
        SelectorBarItem target = ViewModel.SelectedTabIndex switch
        {
            1 => AllCharactersTab,
            2 => BirthdaysTab,
            _ => CountdownTab,
        };
        if (!ReferenceEquals(TabSelectorBar.SelectedItem, target))
            TabSelectorBar.SelectedItem = target;
    }

    private void TabSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (ViewModel is null || sender.SelectedItem is null) return;
        if (ReferenceEquals(sender.SelectedItem, AllCharactersTab))
            ViewModel.SelectedTabIndex = 1;
        else if (ReferenceEquals(sender.SelectedItem, BirthdaysTab))
            ViewModel.SelectedTabIndex = 2;
        else
            ViewModel.SelectedTabIndex = 0;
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

    private async void ManageWatchedButton_Click(object sender, RoutedEventArgs e)
    {
        ManageWatchedBirthdaysDialog dialog = new(ViewModel.BuildWatchCandidates())
        {
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.ApplyWatchedKeysAsync(dialog.GetSelectedKeys());
    }

    private void CharacterCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AggregatedCharacterItem item } element) return;
        _contextCharacter = item;
        if (!item.HasBirthday)
        {
            CharacterWatchMenuItem.IsEnabled = false;
            CharacterWatchMenuItem.Text = "CharactersPage_WatchAction_NoBirthday".GetLocalized();
            CharacterWatchMenuIcon.Glyph = "\uE734";
        }
        else
        {
            CharacterWatchMenuItem.IsEnabled = true;
            CharacterWatchMenuItem.Text = (item.IsWatched
                ? "CharactersPage_WatchAction_Remove"
                : "CharactersPage_WatchAction_Add").GetLocalized();
            CharacterWatchMenuIcon.Glyph = item.IsWatched ? "\uE735" : "\uE734";
        }

        CharacterWatchFlyout.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    private async void CharacterWatchMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_contextCharacter is null) return;
        await ViewModel.ToggleWatchCharacterCommand.ExecuteAsync(_contextCharacter);
    }

    private void BirthdayCard_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BirthdayEntryItem entry } element) return;
        _contextBirthdayEntry = entry;
        BirthdayWatchMenuItem.Text = (entry.IsWatched
            ? "CharactersPage_WatchAction_Remove"
            : "CharactersPage_WatchAction_Add").GetLocalized();
        BirthdayWatchMenuIcon.Glyph = entry.IsWatched ? "\uE735" : "\uE734";
        BirthdayWatchFlyout.ShowAt(element, e.GetPosition(element));
        e.Handled = true;
    }

    private async void BirthdayWatchMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (_contextBirthdayEntry is null) return;
        await ViewModel.ToggleWatchBirthdayEntryCommand.ExecuteAsync(_contextBirthdayEntry);
    }
}
