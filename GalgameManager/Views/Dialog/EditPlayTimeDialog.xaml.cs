using System.Collections.ObjectModel;
using System.Globalization;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Converter;
using GalgameManager.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Dialog;

public sealed partial class EditPlayTimeDialog : ContentDialog
{
    public bool Canceled { get; private set; } = true;

    private readonly ObservableCollection<DisplayPlayTime> _playTimes = new();
    private readonly Galgame _galgame;
    private readonly string _deleteTooltip = "EditPlayTimeDialog_DeleteRowTooltip".GetLocalized();
    private int _playCount;

    public EditPlayTimeDialog(Galgame galgame)
    {
        _galgame = galgame;
        _playCount = galgame.PlayCount;

        InitializeComponent();
        InstantTooltipManager.Attach(this);
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        XamlRoot = App.MainWindow!.Content.XamlRoot;
        Title = "EditPlayTimeDialog_Title".GetLocalized();
        PrimaryButtonText = "Yes".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();

        GameTitleText.Text = _galgame.Name.Value ?? string.Empty;
        PlayCountNumberBox.Value = _playCount;

        List<DisplayPlayTime> initialItems = [];
        foreach (KeyValuePair<string, int> pair in _galgame.PlayedTime)
            initialItems.Add(DisplayPlayTime.Create(pair.Key, pair.Value, _deleteTooltip));

        // 按日期倒序排列，最近记录显示在最顶部便于编辑
        initialItems.Sort((a, b) => b.CompareDateTo(a));
        foreach (DisplayPlayTime item in initialItems)
            _playTimes.Add(item);

        ListView.ItemsSource = _playTimes;
        RefreshSummaryAndEmptyState();

        PrimaryButtonClick += (_, _) =>
        {
            Canceled = false;
            _galgame.PlayCount = Math.Max(0, _playCount);
            _galgame.PlayedTime.Clear();
            int totalTime = 0;

            foreach (DisplayPlayTime time in _playTimes)
            {
                if (time.PlayedTime > 0)
                {
                    _galgame.PlayedTime[time.Date] = time.PlayedTime;
                    totalTime += time.PlayedTime;
                }
            }

            _galgame.TotalPlayTime = totalTime;
        };
    }

    private void PlayCountNumberBox_OnValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        _playCount = double.IsNaN(args.NewValue) ? 0 : Math.Max(0, (int)Math.Round(args.NewValue));
    }

    private void RowDuration_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (sender.DataContext is DisplayPlayTime item)
            item.PlayedTime = double.IsNaN(args.NewValue) ? 0 : Math.Max(0, (int)Math.Round(args.NewValue));
        RefreshSummaryAndEmptyState();
    }

    private void DatePickerFlyout_OnDatePicked(DatePickerFlyout sender, DatePickedEventArgs args)
    {
        DateTime pickedDate = sender.Date.Date;
        string key = pickedDate.ToString("yyyy/M/d", CultureInfo.InvariantCulture);

        DisplayPlayTime? existing = _playTimes.FirstOrDefault(
            t => string.Equals(t.Date, key, StringComparison.Ordinal) ||
                 (t.ParsedDate != DateTime.MinValue && t.ParsedDate.Date == pickedDate));
        if (existing is not null)
        {
            ListView.ScrollIntoView(existing);
            return;
        }

        DisplayPlayTime newTime = DisplayPlayTime.Create(key, 0, _deleteTooltip);
        int insertIndex = 0;
        while (insertIndex < _playTimes.Count && newTime.CompareDateTo(_playTimes[insertIndex]) < 0)
            insertIndex++;

        _playTimes.Insert(insertIndex, newTime);
        ListView.ScrollIntoView(newTime);
        RefreshSummaryAndEmptyState();
    }

    private void DeleteRowButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DisplayPlayTime time })
        {
            _playTimes.Remove(time);
            RefreshSummaryAndEmptyState();
        }
    }

    private void RefreshSummaryAndEmptyState()
    {
        int activeDays = 0;
        int totalMinutes = 0;
        foreach (DisplayPlayTime item in _playTimes)
        {
            if (item.PlayedTime <= 0) continue;
            activeDays++;
            totalMinutes += item.PlayedTime;
        }

        TotalSummaryText.Text = string.Format(
            "EditPlayTimeDialog_TotalSummary".GetLocalized(),
            activeDays,
            TimeToDisplayTimeConverter.Convert(totalMinutes));
        EmptyHintText.Visibility = _playTimes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

public class DisplayPlayTime
{
    public string Date = string.Empty;
    public int PlayedTime;
    public DateTime ParsedDate { get; private set; }
    public string DisplayDate { get; private set; } = string.Empty;
    public string Weekday { get; private set; } = string.Empty;
    public bool HasWeekday => !string.IsNullOrEmpty(Weekday);
    public string DeleteTooltip { get; private set; } = string.Empty;

    public double PlayedTimeValue
    {
        get => PlayedTime;
        set => PlayedTime = double.IsNaN(value) ? 0 : Math.Max(0, (int)Math.Round(value));
    }

    internal static DisplayPlayTime Create(string rawDate, int playedTime, string deleteTooltip)
    {
        DateTime parsed = Utils.TryParseDateGuessCulture(rawDate);
        return new DisplayPlayTime
        {
            Date = rawDate,
            PlayedTime = Math.Max(0, playedTime),
            ParsedDate = parsed,
            DisplayDate = parsed != DateTime.MinValue
                ? parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : rawDate,
            Weekday = parsed != DateTime.MinValue
                ? parsed.ToString("ddd", CultureInfo.CurrentCulture)
                : string.Empty,
            DeleteTooltip = deleteTooltip,
        };
    }

    internal int CompareDateTo(DisplayPlayTime other)
    {
        int parsedCompare = ParsedDate.CompareTo(other.ParsedDate);
        return parsedCompare != 0
            ? parsedCompare
            : string.Compare(Date, other.Date, StringComparison.Ordinal);
    }

    public static bool operator <(DisplayPlayTime x, DisplayPlayTime y) => x.CompareDateTo(y) < 0;

    public static bool operator >(DisplayPlayTime x, DisplayPlayTime y) => x.CompareDateTo(y) > 0;
}
