using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;

namespace GalgameManager.ViewModels;

public sealed record CharacterGenderOption(CharacterGenderFilter Value, string Label);
public sealed record CharacterSortOption(CharacterSortKey Value, string Label);

public sealed partial class WatchedBirthdayCandidate(
    string watchKey,
    string displayName,
    string subtitle,
    string imagePath,
    string dateLabel,
    string countdownLabel,
    string typeLabel,
    int daysUntil,
    bool isStaff,
    bool isSelected) : ObservableObject
{
    public string WatchKey { get; } = watchKey;
    public string DisplayName { get; } = displayName;
    public string Subtitle { get; } = subtitle;
    public string ImagePath { get; } = imagePath;
    public string DateLabel { get; } = dateLabel;
    public string CountdownLabel { get; } = countdownLabel;
    public string TypeLabel { get; } = typeLabel;
    public int DaysUntil { get; } = daysUntil;
    public bool IsStaff { get; } = isStaff;
    [ObservableProperty] private bool _isSelected = isSelected;
}

public partial class CharactersViewModel(
    INavigationService navigationService,
    IGalgameCollectionService galgameService,
    IStaffService staffService,
    ILocalSettingsService? localSettingsService = null
) : ObservableRecipient, INavigationAware
{
    private const int UpcomingWindowDays = 30;

    private List<AggregatedCharacterItem> _allCharacters = [];
    private List<Staff> _allStaffs = [];
    private readonly HashSet<string> _watchedKeys = new(StringComparer.Ordinal);
    private bool _watchedKeysLoaded;
    private int _characterBirthdayCount;
    private int _staffBirthdayCount;
    private int _gameCount;
    private bool _dataDirty = true;
    private bool _hasLoadedOnce;
    private bool _eventsSubscribed;
    private readonly HashSet<Galgame> _subscribedGames = [];

    internal Func<DateTime> TodayProvider { get; set; } = () => DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCountdownTab))]
    [NotifyPropertyChangedFor(nameof(IsCharactersTab))]
    [NotifyPropertyChangedFor(nameof(IsBirthdaysTab))]
    private int _selectedTabIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBirthdayScopeAll))]
    [NotifyPropertyChangedFor(nameof(IsBirthdayScopeCharacters))]
    [NotifyPropertyChangedFor(nameof(IsBirthdayScopeStaff))]
    private BirthdayScope _birthdayScope = BirthdayScope.All;

    [ObservableProperty] private string _searchKey = string.Empty;
    [ObservableProperty] private bool _onlyPrimary;
    [ObservableProperty] private bool _onlyWithBirthday;
    [ObservableProperty] private bool _onlyWithActors;
    [ObservableProperty] private CharacterGenderOption? _selectedGenderOption;
    [ObservableProperty] private CharacterSortOption? _selectedSortOption;
    [ObservableProperty] private string _countdownSummaryText = string.Empty;
    [ObservableProperty] private string _characterSummaryText = string.Empty;
    [ObservableProperty] private string _filteredCountText = string.Empty;
    [ObservableProperty] private string _birthdaySummaryText = string.Empty;
    [ObservableProperty] private BirthdayEntryItem? _nearestWatchedBirthday;

    public bool IsCountdownTab => SelectedTabIndex == 0;
    public bool IsCharactersTab => SelectedTabIndex == 1;
    public bool IsBirthdaysTab => SelectedTabIndex == 2;
    public bool IsBirthdayScopeAll => BirthdayScope == BirthdayScope.All;
    public bool IsBirthdayScopeCharacters => BirthdayScope == BirthdayScope.Characters;
    public bool IsBirthdayScopeStaff => BirthdayScope == BirthdayScope.Staff;

    public bool HasWatchedBirthdays => WatchedBirthdays.Count > 0;
    public bool IsWatchedBirthdaysEmpty => WatchedBirthdays.Count == 0;
    public bool HasOtherWatchedBirthdays => OtherWatchedBirthdays.Count > 0;
    public bool HasFilteredCharacters => FilteredCharacters.Count > 0;
    public bool HasUpcomingBirthdays => UpcomingBirthdays.Count > 0;
    public bool HasBirthdayGroups => BirthdayMonthGroups.Count > 0;
    public bool IsBirthdaysEmpty => BirthdayMonthGroups.Count == 0;

    public IReadOnlyList<CharacterGenderOption> GenderOptions { get; } =
    [
        new(CharacterGenderFilter.All, "CharactersPage_Gender_All".GetLocalized()),
        new(CharacterGenderFilter.Female, "CharactersPage_Gender_Female".GetLocalized()),
        new(CharacterGenderFilter.Male, "CharactersPage_Gender_Male".GetLocalized()),
        new(CharacterGenderFilter.Unknown, "CharactersPage_Gender_Unknown".GetLocalized()),
    ];

    public IReadOnlyList<CharacterSortOption> SortOptions { get; } =
    [
        new(CharacterSortKey.RecentGame, "CharactersPage_Sort_RecentGame".GetLocalized()),
        new(CharacterSortKey.Name, "CharactersPage_Sort_Name".GetLocalized()),
        new(CharacterSortKey.Birthday, "CharactersPage_Sort_Birthday".GetLocalized()),
    ];

    public ObservableCollection<BirthdayEntryItem> WatchedBirthdays { get; } = [];
    public ObservableCollection<BirthdayEntryItem> OtherWatchedBirthdays { get; } = [];
    public ObservableCollection<AggregatedCharacterItem> FilteredCharacters { get; } = [];
    public ObservableCollection<BirthdayEntryItem> UpcomingBirthdays { get; } = [];
    public ObservableCollection<BirthdayMonthGroup> BirthdayMonthGroups { get; } = [];

    public void OnNavigatedTo(object parameter)
    {
        SelectedGenderOption ??= GenderOptions[0];
        SelectedSortOption ??= SortOptions[0];
        EnsureWatchedKeysLoaded();
        EnsureSubscriptions();
        if (!_hasLoadedOnce || _dataDirty)
        {
            RefreshData();
        }
        else
        {
            // 日期可能跨天，生日倒计时仍需刷新；聚合结果无变化时跳过全量重算。
            RebuildBirthdays();
            RebuildWatchedBirthdays();
        }
    }

    public void OnNavigatedFrom()
    {
    }

    private void EnsureSubscriptions()
    {
        if (_eventsSubscribed) return;
        _eventsSubscribed = true;
        galgameService.Galgames.CollectionChanged += OnGalgamesCollectionChanged;
        galgameService.GalgameMutated += OnGalgameMutated;
        staffService.OnGameStaffChanged += OnGameStaffChanged;
        staffService.OnStaffSaved += OnStaffChanged;
        staffService.OnStaffDeleted += OnStaffChanged;
        WeakReferenceMessenger.Default.Register<CharactersViewModel, CharacterChangedMessage>(
            this, static (recipient, _) => recipient._dataDirty = true);
        SyncGameSubscriptions();
    }

    private void SyncGameSubscriptions()
    {
        foreach (Galgame game in _subscribedGames)
            game.Characters.CollectionChanged -= OnGameCharactersChanged;
        _subscribedGames.Clear();
        foreach (Galgame game in galgameService.Galgames)
        {
            game.Characters.CollectionChanged += OnGameCharactersChanged;
            _subscribedGames.Add(game);
        }
    }

    private void OnGalgamesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _dataDirty = true;
        SyncGameSubscriptions();
    }

    private void OnGalgameMutated(object? sender, GalgameMutationEventArgs args) => _dataDirty = true;

    private void OnGameStaffChanged(Galgame game) => _dataDirty = true;

    private void OnStaffChanged(Staff staff) => _dataDirty = true;

    private void OnGameCharactersChanged(object? sender, NotifyCollectionChangedEventArgs e) => _dataDirty = true;

    public void RefreshData()
    {
        EnsureWatchedKeysLoaded();
        _hasLoadedOnce = true;
        _dataDirty = false;
        _gameCount = galgameService.Galgames.Count;
        _allStaffs = staffService.GetStaffs();
        _allCharacters = CharacterAggregationHelper.BuildAggregatedCharacters(
            galgameService.Galgames,
            staffService);
        SyncCharacterWatchedFlags();
        _characterBirthdayCount = _allCharacters.Count(c => c.HasBirthday);
        _staffBirthdayCount = _allStaffs.Count(s => s.BirthDate.HasValue);

        CharacterSummaryText = string.Format(
            "CharactersPage_SummaryFormat".GetLocalized(),
            _allCharacters.Count,
            _gameCount,
            _characterBirthdayCount);
        BirthdaySummaryText = string.Format(
            "CharactersPage_BirthdaySummaryFormat".GetLocalized(),
            _characterBirthdayCount,
            _staffBirthdayCount);

        ApplyCharacterFilter();
        RebuildBirthdays();
        RebuildWatchedBirthdays();
    }

    partial void OnSearchKeyChanged(string value) => ApplyCharacterFilter();
    partial void OnOnlyPrimaryChanged(bool value) => ApplyCharacterFilter();
    partial void OnOnlyWithBirthdayChanged(bool value) => ApplyCharacterFilter();
    partial void OnOnlyWithActorsChanged(bool value) => ApplyCharacterFilter();
    partial void OnSelectedGenderOptionChanged(CharacterGenderOption? value) => ApplyCharacterFilter();
    partial void OnSelectedSortOptionChanged(CharacterSortOption? value) => ApplyCharacterFilter();
    partial void OnBirthdayScopeChanged(BirthdayScope value) => RebuildBirthdays();

    [RelayCommand]
    private void ResetFilters()
    {
        SearchKey = string.Empty;
        OnlyPrimary = false;
        OnlyWithBirthday = false;
        OnlyWithActors = false;
        SelectedGenderOption = GenderOptions[0];
        SelectedSortOption = SortOptions[0];
    }

    [RelayCommand]
    private void OpenCharacter(AggregatedCharacterItem? item)
    {
        if (item is null) return;
        navigationService.NavigateTo(
            typeof(GalgameCharacterViewModel).FullName!,
            new GalgameCharacterPageNavParameter { GalgameCharacter = item.PrimaryCharacter });
    }

    [RelayCommand]
    private void OpenGame(Galgame? game)
    {
        if (game is null) return;
        NavigationHelper.NavigateToGalgamePage(navigationService, new GalgamePageParameter { Galgame = game });
    }

    [RelayCommand]
    private void OpenStaff(Staff? staff)
    {
        if (staff is null) return;
        navigationService.NavigateTo(
            typeof(StaffViewModel).FullName!,
            new StaffPageNavParameter { Staff = staff });
    }

    [RelayCommand]
    private void OpenBirthdayEntry(BirthdayEntryItem? entry)
    {
        if (entry is null) return;
        if (entry.IsStaff && entry.Staff is not null)
        {
            OpenStaff(entry.Staff);
            return;
        }
        if (entry.Character is not null)
        {
            navigationService.NavigateTo(
                typeof(GalgameCharacterViewModel).FullName!,
                new GalgameCharacterPageNavParameter { GalgameCharacter = entry.Character });
        }
    }

    [RelayCommand]
    private async Task ToggleWatchCharacterAsync(AggregatedCharacterItem? item)
    {
        if (item is not { HasBirthday: true }) return;
        await ToggleWatchKeyAsync(item.WatchKey);
    }

    [RelayCommand]
    private async Task ToggleWatchBirthdayEntryAsync(BirthdayEntryItem? entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.WatchKey)) return;
        await ToggleWatchKeyAsync(entry.WatchKey);
    }

    [RelayCommand]
    private async Task RemoveWatchedBirthdayAsync(BirthdayEntryItem? entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.WatchKey)) return;
        if (!_watchedKeys.Remove(entry.WatchKey)) return;
        await SaveWatchedKeysAndRefreshAsync();
    }

    public List<WatchedBirthdayCandidate> BuildWatchCandidates()
    {
        DateTime today = TodayProvider().Date;
        string characterLabel = "CharactersPage_Type_Character".GetLocalized();
        string staffLabel = "CharactersPage_Type_Staff".GetLocalized();
        string todayLabel = "CharactersPage_BirthdayToday".GetLocalized();
        string daysLaterFormat = "CharactersPage_BirthdayDaysLaterFormat".GetLocalized();

        List<BirthdayEntryItem> allEntries = CharacterAggregationHelper.BuildBirthdayEntries(
            _allCharacters,
            _allStaffs,
            BirthdayScope.All,
            today,
            characterLabel,
            staffLabel,
            days => days == 0 ? todayLabel : string.Format(daysLaterFormat, days),
            FormatStaffSubtitle,
            _watchedKeys);

        return allEntries
            .OrderByDescending(e => _watchedKeys.Contains(e.WatchKey))
            .ThenBy(e => e.DaysUntil)
            .ThenBy(e => e.IsStaff)
            .ThenBy(e => e.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new WatchedBirthdayCandidate(
                e.WatchKey,
                e.DisplayName,
                e.Subtitle,
                e.ImagePath,
                e.DateLabel,
                e.CountdownLabel,
                e.TypeLabel,
                e.DaysUntil,
                e.IsStaff,
                _watchedKeys.Contains(e.WatchKey)))
            .ToList();
    }

    public async Task ApplyWatchedKeysAsync(IEnumerable<string> selectedKeys)
    {
        _watchedKeys.Clear();
        foreach (string key in selectedKeys)
            if (!string.IsNullOrWhiteSpace(key))
                _watchedKeys.Add(key);
        _watchedKeysLoaded = true;
        await SaveWatchedKeysAndRefreshAsync();
    }

    private async Task ToggleWatchKeyAsync(string watchKey)
    {
        EnsureWatchedKeysLoaded();
        if (!_watchedKeys.Add(watchKey))
            _watchedKeys.Remove(watchKey);
        await SaveWatchedKeysAndRefreshAsync();
    }

    private async Task SaveWatchedKeysAndRefreshAsync()
    {
        if (localSettingsService is not null)
        {
            List<string> ordered = _watchedKeys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            await localSettingsService.SaveSettingAsync(KeyValues.WatchedBirthdays, ordered);
        }

        SyncCharacterWatchedFlags();
        SyncBirthdayEntryWatchedFlags();
        RebuildWatchedBirthdays();
    }

    private void EnsureWatchedKeysLoaded()
    {
        if (_watchedKeysLoaded) return;
        _watchedKeysLoaded = true;
        if (localSettingsService is null) return;
        Task<List<string>?> task = localSettingsService.ReadSettingAsync<List<string>>(KeyValues.WatchedBirthdays);
        if (task.IsCompletedSuccessfully && task.Result is { } stored)
        {
            foreach (string key in stored)
                if (!string.IsNullOrWhiteSpace(key))
                    _watchedKeys.Add(key);
        }
    }

    private void SyncCharacterWatchedFlags()
    {
        foreach (AggregatedCharacterItem item in _allCharacters)
            item.IsWatched = item.HasBirthday && _watchedKeys.Contains(item.WatchKey);
    }

    private void SyncBirthdayEntryWatchedFlags()
    {
        foreach (BirthdayEntryItem entry in UpcomingBirthdays)
            entry.IsWatched = _watchedKeys.Contains(entry.WatchKey);
        foreach (BirthdayMonthGroup group in BirthdayMonthGroups)
            foreach (BirthdayEntryItem entry in group.Items)
                entry.IsWatched = _watchedKeys.Contains(entry.WatchKey);
    }

    private void RebuildWatchedBirthdays()
    {
        DateTime today = TodayProvider().Date;
        string characterLabel = "CharactersPage_Type_Character".GetLocalized();
        string staffLabel = "CharactersPage_Type_Staff".GetLocalized();
        string todayLabel = "CharactersPage_BirthdayToday".GetLocalized();
        string daysLaterFormat = "CharactersPage_BirthdayDaysLaterFormat".GetLocalized();

        List<BirthdayEntryItem> watched = CharacterAggregationHelper.BuildWatchedBirthdayEntries(
            _allCharacters,
            _allStaffs,
            _watchedKeys,
            today,
            characterLabel,
            staffLabel,
            days => days == 0 ? todayLabel : string.Format(daysLaterFormat, days),
            FormatStaffSubtitle);

        WatchedBirthdays.Clear();
        OtherWatchedBirthdays.Clear();
        for (int i = 0; i < watched.Count; i++)
        {
            WatchedBirthdays.Add(watched[i]);
            if (i > 0) OtherWatchedBirthdays.Add(watched[i]);
        }

        NearestWatchedBirthday = watched.Count > 0 ? watched[0] : null;
        CountdownSummaryText = watched.Count > 0
            ? string.Format(
                "CharactersPage_CountdownSummaryFormat".GetLocalized(),
                watched.Count,
                watched[0].CountdownLabel)
            : "CharactersPage_CountdownEmptySummary".GetLocalized();

        OnPropertyChanged(nameof(HasWatchedBirthdays));
        OnPropertyChanged(nameof(IsWatchedBirthdaysEmpty));
        OnPropertyChanged(nameof(HasOtherWatchedBirthdays));
    }

    private void ApplyCharacterFilter()
    {
        CharacterGenderFilter genderFilter = SelectedGenderOption?.Value ?? CharacterGenderFilter.All;
        CharacterSortKey sortKey = SelectedSortOption?.Value ?? CharacterSortKey.RecentGame;
        List<AggregatedCharacterItem> filtered = CharacterAggregationHelper.FilterAndSortCharacters(
            _allCharacters,
            SearchKey,
            genderFilter,
            OnlyPrimary,
            OnlyWithBirthday,
            OnlyWithActors,
            sortKey);

        FilteredCharacters.Clear();
        foreach (AggregatedCharacterItem item in filtered)
            FilteredCharacters.Add(item);

        FilteredCountText = string.Format(
            "CharactersPage_FilteredCountFormat".GetLocalized(),
            FilteredCharacters.Count,
            _allCharacters.Count);
        OnPropertyChanged(nameof(HasFilteredCharacters));
    }

    private void RebuildBirthdays()
    {
        DateTime today = TodayProvider().Date;
        string characterLabel = "CharactersPage_Type_Character".GetLocalized();
        string staffLabel = "CharactersPage_Type_Staff".GetLocalized();
        string todayLabel = "CharactersPage_BirthdayToday".GetLocalized();
        string daysLaterFormat = "CharactersPage_BirthdayDaysLaterFormat".GetLocalized();
        string monthFormat = "CharactersPage_MonthFormat".GetLocalized();

        List<BirthdayEntryItem> entries = CharacterAggregationHelper.BuildBirthdayEntries(
            _allCharacters,
            _allStaffs,
            BirthdayScope,
            today,
            characterLabel,
            staffLabel,
            days => days == 0 ? todayLabel : string.Format(daysLaterFormat, days),
            FormatStaffSubtitle,
            _watchedKeys);

        UpcomingBirthdays.Clear();
        foreach (BirthdayEntryItem entry in entries
                     .Where(e => e.DaysUntil <= UpcomingWindowDays)
                     .OrderBy(e => e.DaysUntil)
                     .ThenBy(e => e.IsStaff)
                     .ThenBy(e => e.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            UpcomingBirthdays.Add(entry);
        }

        BirthdayMonthGroups.Clear();
        for (int month = 1; month <= 12; month++)
        {
            List<BirthdayEntryItem> monthItems = entries
                .Where(e => e.Month == month)
                .OrderBy(e => e.Day)
                .ThenBy(e => e.IsStaff)
                .ThenBy(e => e.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (monthItems.Count == 0) continue;

            BirthdayMonthGroups.Add(new BirthdayMonthGroup
            {
                Month = month,
                Header = string.Format(monthFormat, month),
                IsCurrentMonth = month == today.Month,
                Items = new ObservableCollection<BirthdayEntryItem>(monthItems),
            });
        }

        OnPropertyChanged(nameof(HasUpcomingBirthdays));
        OnPropertyChanged(nameof(HasBirthdayGroups));
        OnPropertyChanged(nameof(IsBirthdaysEmpty));
    }

    private static string FormatStaffSubtitle(Staff staff)
    {
        List<Career> known = staff.Career.Where(c => c != Career.Unknown).Distinct().Take(2).ToList();
        return known.Count > 0 ? string.Join(", ", known.Select(c => c.GetLocalized())) : string.Empty;
    }
}
