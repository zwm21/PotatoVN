using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace GalgameManager.Views.Dialog;

public sealed partial class BatchChangePlayStatusDialog : ContentDialog
{
    public bool Canceled { get; private set; } = true;
    public bool UploadToBgm { get; private set; }
    public bool UploadToVndb { get; private set; }
    public bool PrivateComment { get; private set; }
    public PlayType SelectedPlayType { get; private set; } = PlayType.None;
    public int SelectedRate { get; private set; }
    public IList<Galgame> SelectedGalgames { get; } = new List<Galgame>();

    private readonly PlayType _defaultPlayType;
    private readonly (PlayType Status, ToggleButton Button)[] _statusButtons;
    private readonly Button[] _ratingButtons;

    public BatchChangePlayStatusDialog(IEnumerable<Galgame> galgames, string title, PlayType defaultPlayType)
    {
        InitializeComponent();
        InstantTooltipManager.Attach(this);
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        XamlRoot = App.MainWindow!.Content.XamlRoot;
        PrimaryButtonText = "Yes".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();
        Title = title;
        _defaultPlayType = defaultPlayType;

        foreach (Galgame game in galgames)
            SelectedGalgames.Add(game);
        DataContext = this;

        _statusButtons =
        [
            (PlayType.WantToPlay, StatusWantToPlayButton),
            (PlayType.Playing, StatusPlayingButton),
            (PlayType.Played, StatusPlayedButton),
            (PlayType.Shelved, StatusShelvedButton),
            (PlayType.Abandoned, StatusAbandonedButton),
        ];

        StatusWantToPlayLabel.Text = PlayType.WantToPlay.GetLocalized();
        StatusPlayingLabel.Text = PlayType.Playing.GetLocalized();
        StatusPlayedLabel.Text = PlayType.Played.GetLocalized();
        StatusShelvedLabel.Text = PlayType.Shelved.GetLocalized();
        StatusAbandonedLabel.Text = PlayType.Abandoned.GetLocalized();

        RatingUnratedText.Text = "ChangePlayStatusDialog_Unrated".GetLocalized();
        string clearRatingLabel = "ChangePlayStatusDialog_ClearRating".GetLocalized();
        ToolTipService.SetToolTip(ClearRatingButton, clearRatingLabel);
        AutomationProperties.SetName(ClearRatingButton, clearRatingLabel);

        _ratingButtons = new Button[RatingButtonsGrid.Children.Count];
        for (int i = 0; i < RatingButtonsGrid.Children.Count; i++)
        {
            Button button = (Button)RatingButtonsGrid.Children[i];
            _ratingButtons[i] = button;
            AutomationProperties.SetName(button, (i + 1).ToString());
        }

        PrimaryButtonClick += (_, _) =>
        {
            Canceled = false;
            UploadToBgm = BgmCheckBox.IsEnabled && (BgmCheckBox.IsChecked ?? false);
            UploadToVndb = VndbCheckBox.IsEnabled && (VndbCheckBox.IsChecked ?? false);
            PrivateComment = PrivateToggle.IsOn;
        };

        Loaded += Init;
    }

    private void Init(object sender, RoutedEventArgs routedEventArgs)
    {
        Galgame? firstGame = SelectedGalgames.FirstOrDefault();
        PlayType initial = _defaultPlayType != PlayType.None ? _defaultPlayType : firstGame?.PlayType ?? PlayType.None;
        if (initial == PlayType.None) initial = PlayType.WantToPlay;

        SelectPlayStatus(initial);
        SetRating(Math.Clamp(firstGame?.MyRate ?? 0, 0, 10));
        PrivateToggle.IsOn = firstGame?.PrivateComment ?? false;

        int total = SelectedGalgames.Count;
        SelectedCountHeader.Text = string.Format("BatchChangePlayStatusDialog_SelectedCount".GetLocalized(), total);

        int bgmCount = SelectedGalgames.Count(g => ChangePlayStatusDialog.HasRssId(g, RssType.Bangumi));
        int vndbCount = SelectedGalgames.Count(g => ChangePlayStatusDialog.HasRssId(g, RssType.Vndb));
        BgmCheckBox.IsEnabled = bgmCount > 0;
        VndbCheckBox.IsEnabled = vndbCount > 0;
        BgmLinkedCountText.Text = string.Format("BatchChangePlayStatusDialog_LinkedCount".GetLocalized(), bgmCount, total);
        VndbLinkedCountText.Text = string.Format("BatchChangePlayStatusDialog_LinkedCount".GetLocalized(), vndbCount, total);
    }

    private void StatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag } && Enum.TryParse(tag, out PlayType status))
            SelectPlayStatus(status);
    }

    private void SelectPlayStatus(PlayType status)
    {
        SelectedPlayType = status;
        foreach ((PlayType itemStatus, ToggleButton button) in _statusButtons)
            button.IsChecked = itemStatus == status;
    }

    private void RatingButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int score))
            SetRating(score == SelectedRate ? 0 : score);
    }

    private void ClearRatingButton_Click(object sender, RoutedEventArgs e) => SetRating(0);

    private void SetRating(int score)
    {
        SelectedRate = Math.Clamp(score, 0, 10);

        Style unselectedStyle = (Style)Resources["TaiRatingUnselectedButtonStyle"];
        Style filledStyle = (Style)Resources["TaiRatingFilledButtonStyle"];
        Style activeStyle = (Style)Resources["TaiRatingActiveButtonStyle"];

        for (int i = 0; i < _ratingButtons.Length; i++)
        {
            int value = i + 1;
            _ratingButtons[i].Style = value == SelectedRate
                ? activeStyle
                : value < SelectedRate
                    ? filledStyle
                    : unselectedStyle;
        }

        bool isRated = SelectedRate > 0;
        RatingBadgeRated.Visibility = isRated ? Visibility.Visible : Visibility.Collapsed;
        RatingBadgeUnrated.Visibility = isRated ? Visibility.Collapsed : Visibility.Visible;
        ClearRatingButton.Visibility = isRated ? Visibility.Visible : Visibility.Collapsed;
        if (isRated)
            RatingBadgeText.Text = $"{SelectedRate} / 10";
    }
}
