using GalgameManager.Helpers;
using GalgameManager.Models.Sources;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace GalgameManager.Views;

public sealed partial class GalgameSettingPage : Page
{
    public GalgameSettingViewModel ViewModel { get; }

    public GalgameSettingPage()
    {
        ViewModel = App.GetService<GalgameSettingViewModel>();
        InitializeComponent();
        ToolTipService.SetToolTip(FetchByIdButton, "GalgameSettingPage_GetInfoFromRss/Label".GetLocalized());
        ToolTipService.SetToolTip(FetchByNameButton, "GalgameSettingPage_GetInfoFromRssWithName/Label".GetLocalized());
    }

    private void SectionTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag }) return;
        bool isBasic = tag == "Basic";
        bool isMedia = tag == "Media";
        bool isLaunch = tag == "Launch";

        BasicTabButton.IsChecked = isBasic;
        MediaTabButton.IsChecked = isMedia;
        LaunchTabButton.IsChecked = isLaunch;

        BasicSectionPanel.Visibility = isBasic ? Visibility.Visible : Visibility.Collapsed;
        MediaSectionPanel.Visibility = isMedia ? Visibility.Visible : Visibility.Collapsed;
        LaunchSectionPanel.Visibility = isLaunch ? Visibility.Visible : Visibility.Collapsed;
        SettingsScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
    }

    // DataTemplate拥有独立名称范围，因此在代码隐藏中把点击事件转发给页面ViewModel。
    private void EditInstallationPath_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GalgameAndPath installation })
        {
            ViewModel.SelectedInstallation = installation;
            ViewModel.SetGalgamePathCommand.Execute(null);
        }
    }

    // DataTemplate拥有独立名称范围，因此在代码隐藏中把点击事件转发给页面ViewModel。
    private void SetPreferredInstallation_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GalgameAndPath installation })
            ViewModel.SetPreferredInstallationCommand.Execute(installation);
    }

    // DataTemplate拥有独立名称范围，因此在代码隐藏中把点击事件转发给页面ViewModel。
    private void OpenInstallationFolder_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GalgameAndPath installation })
            ViewModel.OpenInstallationFolderCommand.Execute(installation);
    }

    // DataTemplate拥有独立名称范围，因此在代码隐藏中把点击事件转发给页面ViewModel。
    private void RemoveInstallation_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GalgameAndPath installation })
            ViewModel.RemoveInstallationCommand.Execute(installation);
    }
}
