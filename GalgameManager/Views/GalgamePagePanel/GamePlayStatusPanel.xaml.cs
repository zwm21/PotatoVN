using System.ComponentModel;
using System.Windows.Input;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;

namespace GalgameManager.Views.GalgamePagePanel;

public partial class GamePlayStatusPanel
{
    public static readonly DependencyProperty EditPlayStatusCommandProperty = DependencyProperty.Register(
        nameof(EditPlayStatusCommand),
        typeof(ICommand),
        typeof(GamePlayStatusPanel),
        new PropertyMetadata(null));

    public ICommand? EditPlayStatusCommand
    {
        get => (ICommand?)GetValue(EditPlayStatusCommandProperty);
        set => SetValue(EditPlayStatusCommandProperty, value);
    }

    private readonly IInfoService _infoService = App.GetService<IInfoService>();
    private readonly INavigationService _navigationService = App.GetService<INavigationService>();
    private readonly ILocalSettingsService _localSettingsService = App.GetService<ILocalSettingsService>();
    private Galgame? _subscribedGame;

    public GamePlayStatusPanel()
    {
        InitializeComponent();
        string editTooltip = "GalgamePage_PlayStatus_EditTooltip".GetLocalized();
        ToolTipService.SetToolTip(PlayStatusPillButton, editTooltip);
        ToolTipService.SetToolTip(MyRatingTile, editTooltip);
        ToolTipService.SetToolTip(TotalPlayTimeTile, "GalgamePage_PlayStatus_OpenHistoryTooltip".GetLocalized());

        Loaded += (_, _) => EnsureSubscribedAndRefresh();
        Unloaded += (_, _) => UnsubscribeGame();
    }

    protected override void Update() => EnsureSubscribedAndRefresh();

    private void EnsureSubscribedAndRefresh()
    {
        UnsubscribeGame();
        if (Game is not null)
        {
            _subscribedGame = Game;
            _subscribedGame.PropertyChanged += OnGamePropertyChanged;
        }
        RefreshStatusSummary();
    }

    private void UnsubscribeGame()
    {
        if (_subscribedGame is null) return;
        _subscribedGame.PropertyChanged -= OnGamePropertyChanged;
        _subscribedGame = null;
    }

    private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Galgame.PlayType) or nameof(Galgame.SavePosition))
            UiThreadInvokeHelper.Invoke(RefreshStatusSummary);
    }

    private void RefreshStatusSummary()
    {
        PlayType status = Game?.PlayType ?? PlayType.None;
        PlayStatusLabel.Text = status.GetLocalized();
        PlayStatusGlyph.Glyph = status switch
        {
            PlayType.WantToPlay => "\uE734",
            PlayType.Playing => "\uE768",
            PlayType.Played => "\uE73E",
            PlayType.Shelved => "\uE769",
            PlayType.Abandoned => "\uE711",
            _ => "\uE74C",
        };
        SavePositionCard.Visibility = !string.IsNullOrWhiteSpace(Game?.SavePosition)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void ChangeTimeFormat(object sender, RightTappedRoutedEventArgs e)
    {
        try
        {
            var current = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.TimeAsHour);
            await _localSettingsService.SaveSettingAsync(KeyValues.TimeAsHour, !current);
            Game?.RaisePropertyChanged(nameof(Galgame.TotalPlayTime));
        }
        catch (Exception ex)
        {
            _infoService.Event(EventType.PageError, InfoBarSeverity.Error, "Oops, something went wrong", ex);
        }
    }

    private void ClickTotalPlayTime(object sender, RoutedEventArgs e)
    {
        if (Game is null) return;
        _navigationService.NavigateTo(typeof(PlayedTimeViewModel).FullName!, Game);
    }
}

public partial class RattingConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not int ratting || ratting == 0) return Galgame.DefaultString;
        return $"{ratting} / 10";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => 0;
}

public partial class CommentVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not string comment || string.IsNullOrWhiteSpace(comment)) return Visibility.Collapsed;
        return Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => string.Empty;
}
