using System.Collections.ObjectModel;
using System.ComponentModel;
using GalgameManager.Helpers;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Dialog;

public sealed partial class ManageWatchedBirthdaysDialog : ContentDialog
{
    private readonly List<WatchedBirthdayCandidate> _allCandidates;
    private BirthdayScope _scope = BirthdayScope.All;

    public ObservableCollection<WatchedBirthdayCandidate> FilteredCandidates { get; } = [];

    public ManageWatchedBirthdaysDialog(IEnumerable<WatchedBirthdayCandidate> candidates)
    {
        _allCandidates = candidates.ToList();
        InitializeComponent();
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        Title = "CharactersPage_WatchDialog_Title".GetLocalized();
        PrimaryButtonText = "Yes".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();

        foreach (WatchedBirthdayCandidate candidate in _allCandidates)
            candidate.PropertyChanged += Candidate_PropertyChanged;

        Unloaded += (_, _) =>
        {
            foreach (WatchedBirthdayCandidate candidate in _allCandidates)
                candidate.PropertyChanged -= Candidate_PropertyChanged;
        };

        UpdateSelectedCount();
        ApplyFilter();
    }

    public List<string> GetSelectedKeys() =>
        _allCandidates.Where(c => c.IsSelected).Select(c => c.WatchKey).ToList();

    private void Candidate_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WatchedBirthdayCandidate.IsSelected)) return;
        UpdateSelectedCount();
        if (OnlySelectedToggle.IsChecked == true)
            ApplyFilter();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ScopeSelectorBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is null) return;
        if (ReferenceEquals(sender.SelectedItem, ScopeCharactersItem))
            _scope = BirthdayScope.Characters;
        else if (ReferenceEquals(sender.SelectedItem, ScopeStaffItem))
            _scope = BirthdayScope.Staff;
        else
            _scope = BirthdayScope.All;
        ApplyFilter();
    }

    private void OnlySelectedToggle_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

    private void CandidateListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is WatchedBirthdayCandidate candidate)
            candidate.IsSelected = !candidate.IsSelected;
    }

    private void UpdateSelectedCount()
    {
        int count = _allCandidates.Count(c => c.IsSelected);
        SelectedCountText.Text = string.Format("CharactersPage_WatchDialog_SelectedCount".GetLocalized(), count);
    }

    private void ApplyFilter()
    {
        string query = SearchBox?.Text?.Trim() ?? string.Empty;
        bool onlySelected = OnlySelectedToggle?.IsChecked == true;

        FilteredCandidates.Clear();
        foreach (WatchedBirthdayCandidate candidate in _allCandidates)
        {
            if (_scope == BirthdayScope.Characters && candidate.IsStaff) continue;
            if (_scope == BirthdayScope.Staff && !candidate.IsStaff) continue;
            if (onlySelected && !candidate.IsSelected) continue;
            if (!string.IsNullOrEmpty(query) &&
                !candidate.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !candidate.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !candidate.DateLabel.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            FilteredCandidates.Add(candidate);
        }

        if (EmptyHintText is not null)
            EmptyHintText.Visibility = FilteredCandidates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
