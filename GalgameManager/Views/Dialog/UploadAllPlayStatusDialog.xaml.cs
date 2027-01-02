using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using Microsoft.UI.Xaml;

namespace GalgameManager.Views.Dialog;

public sealed partial class UploadAllPlayStatusDialog
{
    public bool Canceled = true;
    public bool SelectedBangumi { get; private set; }
    public bool SelectedVndb { get; private set; }

    public UploadAllPlayStatusDialog()
    {
        InitializeComponent();
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        XamlRoot = App.MainWindow!.Content!.XamlRoot;
        PrimaryButtonText = "Yes".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();
        Title = "UploadAllPlayStatusDialog_Title".GetLocalized();

        ILocalSettingsService settings = App.GetService<ILocalSettingsService>();
        BgmAccount? bgmState = settings.ReadSettingAsync<BgmAccount>(KeyValues.BangumiAccount).Result;
        VndbAccount? vndbAccount = settings.ReadSettingAsync<VndbAccount>(KeyValues.VndbAccount).Result;

        bool hasBangumi = bgmState is not null;
        bool hasVndb = vndbAccount is not null;

        IGalgameCollectionService galgameService = App.GetService<IGalgameCollectionService>();
        int totalGames = galgameService.Galgames.Count;
        int bgmLinked = galgameService.Galgames.Count(g => ChangePlayStatusDialog.HasRssId(g, RssType.Bangumi));
        int vndbLinked = galgameService.Galgames.Count(g => ChangePlayStatusDialog.HasRssId(g, RssType.Vndb));

        string connectedLabel = "AccountPage_Status_Connected".GetLocalized();
        string disconnectedLabel = "AccountPage_Status_Disconnected".GetLocalized();
        string linkedFormat = "UploadAllPlayStatusDialog_LinkedSummary".GetLocalized();

        BangumiCheckBox.IsEnabled = hasBangumi;
        BangumiCheckBox.IsChecked = hasBangumi;
        BangumiConnectedDot.Visibility = hasBangumi ? Visibility.Visible : Visibility.Collapsed;
        BangumiDisconnectedDot.Visibility = hasBangumi ? Visibility.Collapsed : Visibility.Visible;
        BangumiStatusText.Text = hasBangumi ? connectedLabel : disconnectedLabel;
        BangumiLinkedText.Text = string.Format(linkedFormat, bgmLinked, totalGames);

        VndbCheckBox.IsEnabled = hasVndb;
        VndbCheckBox.IsChecked = hasVndb;
        VndbConnectedDot.Visibility = hasVndb ? Visibility.Visible : Visibility.Collapsed;
        VndbDisconnectedDot.Visibility = hasVndb ? Visibility.Collapsed : Visibility.Visible;
        VndbStatusText.Text = hasVndb ? connectedLabel : disconnectedLabel;
        VndbLinkedText.Text = string.Format(linkedFormat, vndbLinked, totalGames);

        UpdatePrimaryButtonState();

        PrimaryButtonClick += (_, _) =>
        {
            Canceled = false;
            SelectedBangumi = BangumiCheckBox.IsEnabled && BangumiCheckBox.IsChecked == true;
            SelectedVndb = VndbCheckBox.IsEnabled && VndbCheckBox.IsChecked == true;
        };
    }

    private void TargetCheckBox_Changed(object sender, RoutedEventArgs e) => UpdatePrimaryButtonState();

    private void UpdatePrimaryButtonState()
    {
        IsPrimaryButtonEnabled =
            (BangumiCheckBox.IsEnabled && BangumiCheckBox.IsChecked == true) ||
            (VndbCheckBox.IsEnabled && VndbCheckBox.IsChecked == true);
    }
}
