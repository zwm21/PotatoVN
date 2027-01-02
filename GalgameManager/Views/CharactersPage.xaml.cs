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
    private bool _isSyncingTabSelection;
    private bool _isSyncingScopeSelection;

    public CharactersPage()
    {
        ViewModel = App.GetService<CharactersViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
        SyncTabSelectorBarSelection();
        Loaded += CharactersPage_Loaded;
    }

    private void CharactersPage_Loaded(object sender, RoutedEventArgs e)
    {
        SyncTabSelectorBarSelection();
    }

    private void SyncTabSelectorBarSelection()
    {
        SelectorBarItem target = ViewModel.SelectedTabIndex switch
        {
            1 => AllCharactersTab,
            2 => BirthdaysTab,
            _ => CountdownTab,
        };
        if (ReferenceEquals(TabSelectorBar.SelectedItem, target)) return;

        _isSyncingTabSelection = true;
        try
        {
            TabSelectorBar.SelectedItem = target;
        }
        finally
        {
            _isSyncingTabSelection = false;
        }
    }

    private int GetTabIndex(SelectorBarItem item)
    {
        if (ReferenceEquals(item, AllCharactersTab)) return 1;
        if (ReferenceEquals(item, BirthdaysTab)) return 2;
        return 0;
    }

    private void TabSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_isSyncingTabSelection || !IsLoaded || ViewModel is null || sender.SelectedItem is null) return;
        int nextIndex = GetTabIndex(sender.SelectedItem);
        if (nextIndex == ViewModel.SelectedTabIndex) return;

        // WinUI SelectorBar 可在 MeasureOverride 中同步触发 SelectionChanged；
        // 页签容器使用 x:Load，延迟到布局结束后再切换，避免 UnloadObject 修改父容器子集合抛出 0x800F1000。
        if (DispatcherQueue is { } dispatcher)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (TabSelectorBar.SelectedItem is null) return;
                int currentIndex = GetTabIndex(TabSelectorBar.SelectedItem);
                if (ViewModel.SelectedTabIndex != currentIndex)
                    ViewModel.SelectedTabIndex = currentIndex;
            });
        }
        else
        {
            ViewModel.SelectedTabIndex = nextIndex;
        }
    }

    private void BirthdayScopeBar_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not SelectorBar bar) return;
        SelectorBarItem target = ViewModel.BirthdayScope switch
        {
            BirthdayScope.Characters => ScopeCharactersItem,
            BirthdayScope.Staff => ScopeStaffItem,
            _ => ScopeAllItem,
        };
        if (ReferenceEquals(bar.SelectedItem, target)) return;

        _isSyncingScopeSelection = true;
        try
        {
            bar.SelectedItem = target;
        }
        finally
        {
            _isSyncingScopeSelection = false;
        }
    }

    private BirthdayScope GetBirthdayScope(SelectorBarItem item)
    {
        if (ReferenceEquals(item, ScopeCharactersItem)) return BirthdayScope.Characters;
        if (ReferenceEquals(item, ScopeStaffItem)) return BirthdayScope.Staff;
        return BirthdayScope.All;
    }

    private void BirthdayScopeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_isSyncingScopeSelection || !sender.IsLoaded || ViewModel is null || sender.SelectedItem is null) return;
        BirthdayScope nextScope = GetBirthdayScope(sender.SelectedItem);
        if (nextScope == ViewModel.BirthdayScope) return;

        if (DispatcherQueue is { } dispatcher)
        {
            dispatcher.TryEnqueue(() =>
            {
                if (sender.SelectedItem is null) return;
                BirthdayScope currentScope = GetBirthdayScope(sender.SelectedItem);
                if (ViewModel.BirthdayScope != currentScope)
                    ViewModel.BirthdayScope = currentScope;
            });
        }
        else
        {
            ViewModel.BirthdayScope = nextScope;
        }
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
