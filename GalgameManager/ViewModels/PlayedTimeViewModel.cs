using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Converter;
using GalgameManager.Models;
using GalgameManager.Views.Dialog;

namespace GalgameManager.ViewModels;

public readonly record struct PlayedTimeSummary(
    int TotalMinutes,
    int ActiveDays,
    int AverageMinutesPerDay,
    int PeakMinutes,
    string PeakDateDisplay);

public partial class PlayedTimeViewModel : ObservableObject, INavigationAware
{
    private const double MinVisibleBarWidth = 6;

    [ObservableProperty] private Galgame _game = new();
    [ObservableProperty] private string _totalPlayTimeText = string.Empty;
    [ObservableProperty] private string _activeDaysText = string.Empty;
    [ObservableProperty] private string _averagePerDayText = string.Empty;
    [ObservableProperty] private string _peakDayDurationText = string.Empty;
    [ObservableProperty] private string _peakDayDateText = string.Empty;
    [ObservableProperty] private string _playCountText = string.Empty;
    [ObservableProperty] private string _recordCountText = "0";
    [ObservableProperty] private bool _hasRecords;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _isSortByDate = true;
    [ObservableProperty] private bool _isSortByDuration;

    public ObservableCollection<PlayTimeViewModelItem> Items { get; } = new();

    private readonly INavigationService _navigationService;
    private readonly IGalgameCollectionService _galgameCollectionService;
    private readonly Func<int, string> _durationFormatter;
    private readonly Func<string, string> _localizer;
    private double _barTrackWidth;

    public PlayedTimeViewModel(INavigationService navigationService, IGalgameCollectionService gameCollectionService)
        : this(navigationService, gameCollectionService, TimeToDisplayTimeConverter.Convert, static key => key.GetLocalized())
    {
    }

    internal PlayedTimeViewModel(
        INavigationService navigationService,
        IGalgameCollectionService gameCollectionService,
        Func<int, string> durationFormatter,
        Func<string, string> localizer)
    {
        _navigationService = navigationService;
        _galgameCollectionService = gameCollectionService;
        _durationFormatter = durationFormatter;
        _localizer = localizer;
    }

    public void OnNavigatedTo(object parameter)
    {
        Debug.Assert(parameter is Galgame);
        if (parameter is not Galgame galgame) return;
        Game = galgame;
        Update();
    }

    public void OnNavigatedFrom()
    {
    }

    public void UpdateBarTrackWidth(double trackWidth)
    {
        _barTrackWidth = Math.Max(trackWidth, 0);
        UpdateWidth();
    }

    [RelayCommand]
    private void SortByDate()
    {
        if (IsSortByDate) return;
        IsSortByDate = true;
        IsSortByDuration = false;
        Update();
    }

    [RelayCommand]
    private void SortByDuration()
    {
        if (IsSortByDuration) return;
        IsSortByDate = false;
        IsSortByDuration = true;
        Update();
    }

    internal void Update()
    {
        PlayedTimeSummary summary = ComputeSummary(Game.PlayedTime);

        TotalPlayTimeText = _durationFormatter(summary.TotalMinutes);
        ActiveDaysText = string.Format(_localizer("PlayedTimePage_DaysFormat"), summary.ActiveDays);
        AveragePerDayText = summary.ActiveDays > 0
            ? _durationFormatter(summary.AverageMinutesPerDay)
            : Galgame.DefaultString;
        PeakDayDurationText = summary.PeakMinutes > 0
            ? _durationFormatter(summary.PeakMinutes)
            : Galgame.DefaultString;
        PeakDayDateText = summary.PeakDateDisplay;
        PlayCountText = string.Format(_localizer("PlayedTimePage_PlayCountFormat"), Game.PlayCount);

        IReadOnlyList<PlayTimeViewModelItem> built = BuildDailyItems(
            Game.PlayedTime,
            sortByDuration: IsSortByDuration,
            _durationFormatter);

        Items.Clear();
        foreach (PlayTimeViewModelItem item in built)
            Items.Add(item);

        RecordCountText = Items.Count.ToString();
        HasRecords = Items.Count > 0;
        IsEmpty = Items.Count == 0;
        UpdateWidth();
    }

    internal static PlayedTimeSummary ComputeSummary(IDictionary<string, int> playedTime)
    {
        int totalMinutes = 0;
        int activeDays = 0;
        int peakMinutes = 0;
        DateTime peakParsedDate = DateTime.MinValue;
        string peakRawDate = string.Empty;

        foreach (KeyValuePair<string, int> pair in playedTime)
        {
            if (pair.Value <= 0) continue;
            totalMinutes += pair.Value;
            activeDays++;

            DateTime parsed = Utils.TryParseDateGuessCulture(pair.Key);
            if (pair.Value > peakMinutes || (pair.Value == peakMinutes && parsed > peakParsedDate))
            {
                peakMinutes = pair.Value;
                peakParsedDate = parsed;
                peakRawDate = pair.Key;
            }
        }

        int average = activeDays > 0 ? (int)Math.Round((double)totalMinutes / activeDays) : 0;
        string peakDisplay = peakMinutes > 0 ? FormatDateDisplay(peakRawDate, peakParsedDate) : string.Empty;
        return new PlayedTimeSummary(totalMinutes, activeDays, average, peakMinutes, peakDisplay);
    }

    internal static IReadOnlyList<PlayTimeViewModelItem> BuildDailyItems(
        IDictionary<string, int> playedTime,
        bool sortByDuration,
        Func<int, string> durationFormatter)
    {
        List<(string RawDate, DateTime ParsedDate, int Minutes)> entries = [];
        int totalMinutes = 0;
        int maxMinutes = 0;

        foreach (KeyValuePair<string, int> pair in playedTime)
        {
            if (pair.Value <= 0) continue;
            DateTime parsed = Utils.TryParseDateGuessCulture(pair.Key);
            entries.Add((pair.Key, parsed, pair.Value));
            totalMinutes += pair.Value;
            if (pair.Value > maxMinutes) maxMinutes = pair.Value;
        }

        entries.Sort((a, b) =>
        {
            if (sortByDuration)
            {
                int durationCompare = b.Minutes.CompareTo(a.Minutes);
                if (durationCompare != 0) return durationCompare;
            }
            int dateCompare = b.ParsedDate.CompareTo(a.ParsedDate);
            return dateCompare != 0 ? dateCompare : string.Compare(b.RawDate, a.RawDate, StringComparison.Ordinal);
        });

        List<PlayTimeViewModelItem> result = new(entries.Count);
        foreach ((string rawDate, DateTime parsedDate, int minutes) in entries)
        {
            string displayDate = FormatDateDisplay(rawDate, parsedDate);
            string weekday = parsedDate != DateTime.MinValue
                ? parsedDate.ToString("ddd", CultureInfo.CurrentCulture)
                : string.Empty;
            double share = totalMinutes > 0 ? minutes * 100.0 / totalMinutes : 0;
            string shareText = share is > 0 and < 1
                ? "<1%"
                : $"{Math.Round(share):0}%";

            result.Add(new PlayTimeViewModelItem(
                displayDate,
                weekday,
                minutes,
                durationFormatter(minutes),
                shareText,
                isPeakDay: minutes == maxMinutes && maxMinutes > 0));
        }

        return result;
    }

    internal static string FormatDateDisplay(string rawDate, DateTime parsedDate) =>
        parsedDate != DateTime.MinValue
            ? parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : rawDate;

    private void UpdateWidth()
    {
        int maxPlayTime = Items.Count > 0 ? Items.Max(i => i.PlayTime) : 1;
        if (maxPlayTime <= 0) maxPlayTime = 1;
        foreach (PlayTimeViewModelItem item in Items)
            item.UpdateWidth(_barTrackWidth, maxPlayTime, MinVisibleBarWidth);
    }

    [RelayCommand]
    private void Back()
    {
        _navigationService.GoBack();
    }

    [RelayCommand]
    private async Task Edit()
    {
        EditPlayTimeDialog dialog = new(Game);
        await dialog.ShowAsync();
        if (dialog.Canceled) return;

        Game.LastPlayTime = Game.PlayedTime.Count > 0
            ? Game.PlayedTime.Keys.Select(Utils.TryParseDateGuessCulture).Max()
            : DateTime.MinValue;
        await _galgameCollectionService.SaveGalgameAsync(Game);
        Update();
    }
}

public partial class PlayTimeViewModelItem : ObservableObject
{
    [ObservableProperty] private double _width;
    [ObservableProperty] private int _playTime;
    [ObservableProperty] private string _date;
    public string Weekday { get; }
    public string DisplayTime { get; }
    public string ShareText { get; }
    public bool IsPeakDay { get; }
    public bool HasWeekday => !string.IsNullOrEmpty(Weekday);

    public PlayTimeViewModelItem(
        string date,
        string weekday,
        int playTime,
        string displayTime,
        string shareText,
        bool isPeakDay)
    {
        _date = date;
        Weekday = weekday;
        _playTime = playTime;
        DisplayTime = displayTime;
        ShareText = shareText;
        IsPeakDay = isPeakDay;
    }

    public void UpdateWidth(double trackWidth, double maxPlayTime, double minVisibleWidth = 6)
    {
        if (trackWidth <= 0 || PlayTime <= 0 || maxPlayTime <= 0)
        {
            Width = 0;
            return;
        }
        double computed = trackWidth * PlayTime / maxPlayTime;
        Width = Math.Clamp(computed, Math.Min(minVisibleWidth, trackWidth), trackWidth);
    }
}
