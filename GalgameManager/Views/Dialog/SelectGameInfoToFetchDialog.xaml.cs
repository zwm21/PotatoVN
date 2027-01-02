using GalgameManager.Enums;
using GalgameManager.Helpers;
using Microsoft.UI.Xaml;

namespace GalgameManager.Views.Dialog;

public sealed partial class SelectGameInfoToFetchDialog
{
    public bool Canceled = true;
    public GameParseType SelectedParseTypes { get; private set; } = GameParseType.All;
    public bool IncludingSubSources { get; private set; }

    public SelectGameInfoToFetchDialog(bool showIncludingSubSourcesCheckBox = true)
    {
        InitializeComponent();
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        XamlRoot = App.MainWindow!.Content!.XamlRoot;
        PrimaryButtonText = "SelectGameInfoToFetchDialog_Fetch".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();
        Title = "SelectGameInfoToFetchDialog_Title".GetLocalized();

        GameInfoLabel.Text = "SelectGameInfoToFetchDialog_GameInfo/Content".GetLocalized();
        HeaderImageLabel.Text = "SelectGameInfoToFetchDialog_HeaderImage/Content".GetLocalized();
        ImageLabel.Text = "SelectGameInfoToFetchDialog_Image/Content".GetLocalized();
        CharacterLabel.Text = "SelectGameInfoToFetchDialog_Character/Content".GetLocalized();
        PlayStatusLabel.Text = "SelectGameInfoToFetchDialog_PlayStatus/Content".GetLocalized();

        if (!showIncludingSubSourcesCheckBox)
            SubSourcesCard.Visibility = Visibility.Collapsed;

        UpdatePrimaryButtonEnabled();

        PrimaryButtonClick += (_, _) =>
        {
            SelectedParseTypes = 0;
            Canceled = false;

            if (GameInfoCheckBox.IsChecked == true)
                SelectedParseTypes |= GameParseType.GameInfo;
            if (HeaderImageCheckBox.IsChecked == true)
                SelectedParseTypes |= GameParseType.HeaderImage;
            if (ImageCheckBox.IsChecked == true)
                SelectedParseTypes |= GameParseType.Image;
            if (CharacterCheckBox.IsChecked == true)
                SelectedParseTypes |= GameParseType.Character;
            if (PlayStatusCheckBox.IsChecked == true)
                SelectedParseTypes |= GameParseType.PlayStatus;

            IncludingSubSources = IncludingSubSourcesCheckBox.IsChecked == true;
        };
    }

    private void Option_Changed(object sender, RoutedEventArgs e) => UpdatePrimaryButtonEnabled();

    private void PresetAll_Click(object sender, RoutedEventArgs e)
    {
        GameInfoCheckBox.IsChecked = true;
        HeaderImageCheckBox.IsChecked = true;
        ImageCheckBox.IsChecked = true;
        CharacterCheckBox.IsChecked = true;
        PlayStatusCheckBox.IsChecked = true;
    }

    private void PresetImages_Click(object sender, RoutedEventArgs e)
    {
        GameInfoCheckBox.IsChecked = false;
        HeaderImageCheckBox.IsChecked = true;
        ImageCheckBox.IsChecked = true;
        CharacterCheckBox.IsChecked = false;
        PlayStatusCheckBox.IsChecked = false;
    }

    private void PresetMetadata_Click(object sender, RoutedEventArgs e)
    {
        GameInfoCheckBox.IsChecked = true;
        HeaderImageCheckBox.IsChecked = false;
        ImageCheckBox.IsChecked = false;
        CharacterCheckBox.IsChecked = true;
        PlayStatusCheckBox.IsChecked = true;
    }

    private void UpdatePrimaryButtonEnabled()
    {
        IsPrimaryButtonEnabled =
            GameInfoCheckBox.IsChecked == true ||
            HeaderImageCheckBox.IsChecked == true ||
            ImageCheckBox.IsChecked == true ||
            CharacterCheckBox.IsChecked == true ||
            PlayStatusCheckBox.IsChecked == true;
    }
}
