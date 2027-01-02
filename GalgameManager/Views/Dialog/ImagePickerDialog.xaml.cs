using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Dialog;

public sealed partial class ImagePickerDialog : ContentDialog
{
    public ObservableCollection<ImagePickerItem> Images { get; } = new();
    public string? SelectedImageUrl { get; private set; }
    public double ItemWidth { get; set; }
    public double ItemHeight { get; set; }

    public ImagePickerDialog(IEnumerable<string> images, GameParseType type = GameParseType.Image)
    {
        bool isHeader = type == GameParseType.HeaderImage;
        ItemWidth = isHeader ? 320 : 150;
        ItemHeight = isHeader ? 180 : 209;

        InitializeComponent();
        InstantTooltipManager.Attach(this);
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        Title = "GalgameSettingPage_PickImage/Content".GetLocalized();
        PrimaryButtonText = "Yes".GetLocalized();
        CloseButtonText = "Cancel".GetLocalized();
        DefaultButton = ContentDialogButton.Primary;
        IsPrimaryButtonEnabled = false;

        int index = 1;
        foreach (string url in images.Where(img => !string.IsNullOrEmpty(img)))
        {
            Images.Add(new ImagePickerItem { Url = url, Index = index++ });
        }

        CountSummaryText.Text = string.Format("ImagePickerDialog_CountSummary".GetLocalized(), Images.Count);
    }

    private void ImageGridView_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is GridView { SelectedItem: ImagePickerItem item })
        {
            SelectedImageUrl = item.Url;
            IsPrimaryButtonEnabled = true;
            SelectedBadgeText.Text = string.Format("ImagePickerDialog_SelectedBadge".GetLocalized(), item.Index);
            SelectedBadge.Visibility = Visibility.Visible;
        }
        else
        {
            SelectedImageUrl = null;
            IsPrimaryButtonEnabled = false;
            SelectedBadge.Visibility = Visibility.Collapsed;
        }
    }
}

public class ImagePickerItem : ObservableObject
{
    public string Url { get; set; } = string.Empty;
    public int Index { get; set; }
    public string IndexLabel => $"#{Index}";
}
