using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Converter;
using GalgameManager.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace GalgameManager.Views.Dialog;

public sealed partial class ChangePlayStatusDialog : ContentDialog
{
    private const int BgmCommentSoftLimit = 200;

    /// <summary>
    /// 是否被取消了
    /// </summary>
    public bool Canceled = true;

    public bool UploadToBgm;
    public bool UploadToVndb;
    public Galgame Game => _galgame;

    private readonly Galgame _galgame;
    private PlayType _selectedPlayType;
    private int _selectedRate;
    private (PlayType Status, ToggleButton Button)[] _statusButtons = [];
    private Button[] _ratingButtons = [];

    /// <summary>
    /// 修改游玩状态的对话框
    /// </summary>
    /// <param name="galgame">游戏</param>
    public ChangePlayStatusDialog(Galgame galgame)
    {
        _galgame = galgame;

        InitializeComponent();
        InstantTooltipManager.Attach(this);
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        XamlRoot = App.MainWindow!.Content.XamlRoot;
        Title = "ChangePlayStatusDialog_Title".GetLocalized();
        PrimaryButtonText = "Yes".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();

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
            _galgame.PlayType = PlayType.None; // 先清空（确保分类事件能被触发）
            _galgame.PlayType = _selectedPlayType;
            _galgame.MyRate = _selectedRate;
            _galgame.PrivateComment = PrivateToggle.IsOn;
            _galgame.Comment = CommentBox.Text;
        };

        Loaded += Init;
    }

    private void Init(object sender, RoutedEventArgs routedEventArgs)
    {
        GameTitleText.Text = _galgame.Name.Value ?? string.Empty;
        string? developer = _galgame.Developer.Value;
        bool hasDeveloper = !string.IsNullOrWhiteSpace(developer) && developer != Galgame.DefaultString;
        GameMetaText.Text = hasDeveloper ? developer : string.Empty;
        GameMetaText.Visibility = hasDeveloper ? Visibility.Visible : Visibility.Collapsed;

        if (_galgame.TotalPlayTime > 0)
        {
            PlayTimeText.Text = TimeToDisplayTimeConverter.Convert(_galgame.TotalPlayTime);
            PlayTimeBadge.Visibility = Visibility.Visible;
        }
        else
        {
            PlayTimeBadge.Visibility = Visibility.Collapsed;
        }

        PlayType initialStatus = _galgame.PlayType == PlayType.None ? PlayType.WantToPlay : _galgame.PlayType;
        SelectPlayStatus(initialStatus);
        SetRating(Math.Clamp(_galgame.MyRate, 0, 10));

        CommentBox.Text = _galgame.Comment ?? string.Empty;
        PrivateToggle.IsOn = _galgame.PrivateComment;

        bool hasBgmId = HasRssId(_galgame, RssType.Bangumi);
        BgmCheckBox.IsEnabled = hasBgmId;
        BgmUnlinkedBadge.Visibility = hasBgmId ? Visibility.Collapsed : Visibility.Visible;

        bool hasVndbId = HasRssId(_galgame, RssType.Vndb);
        VndbCheckBox.IsEnabled = hasVndbId;
        VndbUnlinkedBadge.Visibility = hasVndbId ? Visibility.Collapsed : Visibility.Visible;

        UpdateCommentCount();
    }

    private void StatusButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tag } && Enum.TryParse(tag, out PlayType status))
            SelectPlayStatus(status);
    }

    private void SelectPlayStatus(PlayType status)
    {
        _selectedPlayType = status;
        foreach ((PlayType itemStatus, ToggleButton button) in _statusButtons)
            button.IsChecked = itemStatus == status;
    }

    private void RatingButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int score))
            SetRating(score == _selectedRate ? 0 : score);
    }

    private void ClearRatingButton_Click(object sender, RoutedEventArgs e) => SetRating(0);

    private void SetRating(int score)
    {
        _selectedRate = Math.Clamp(score, 0, 10);

        Style unselectedStyle = (Style)Resources["TaiRatingUnselectedButtonStyle"];
        Style filledStyle = (Style)Resources["TaiRatingFilledButtonStyle"];
        Style activeStyle = (Style)Resources["TaiRatingActiveButtonStyle"];

        for (int i = 0; i < _ratingButtons.Length; i++)
        {
            int value = i + 1;
            _ratingButtons[i].Style = value == _selectedRate
                ? activeStyle
                : value < _selectedRate
                    ? filledStyle
                    : unselectedStyle;
        }

        bool isRated = _selectedRate > 0;
        RatingBadgeRated.Visibility = isRated ? Visibility.Visible : Visibility.Collapsed;
        RatingBadgeUnrated.Visibility = isRated ? Visibility.Collapsed : Visibility.Visible;
        ClearRatingButton.Visibility = isRated ? Visibility.Visible : Visibility.Collapsed;
        if (isRated)
            RatingBadgeText.Text = $"{_selectedRate} / 10";
    }

    private void CommentBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCommentCount();

    private void BgmCheckBox_Changed(object sender, RoutedEventArgs e) => UpdateCommentCount();

    private void UpdateCommentCount()
    {
        int length = CommentBox.Text?.Length ?? 0;
        bool syncToBgm = BgmCheckBox.IsEnabled && (BgmCheckBox.IsChecked ?? false);

        if (syncToBgm)
        {
            string text = $"{length} / {BgmCommentSoftLimit}";
            bool overLimit = length > BgmCommentSoftLimit;
            CommentCountNormalText.Text = text;
            CommentCountWarningText.Text = text;
            CommentCountNormalText.Visibility = overLimit ? Visibility.Collapsed : Visibility.Visible;
            CommentCountWarningText.Visibility = overLimit ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            CommentCountNormalText.Text = string.Format("ChangePlayStatusDialog_CommentCount".GetLocalized(), length);
            CommentCountNormalText.Visibility = Visibility.Visible;
            CommentCountWarningText.Visibility = Visibility.Collapsed;
        }
    }

    internal static bool HasRssId(Galgame galgame, RssType rssType)
    {
        int index = (int)rssType;
        return index >= 0 &&
               index < galgame.Ids.Length &&
               !string.IsNullOrWhiteSpace(galgame.Ids[index]);
    }
}
