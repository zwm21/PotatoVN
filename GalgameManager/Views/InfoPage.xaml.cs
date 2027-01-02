using Windows.ApplicationModel.DataTransfer;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views;

public sealed partial class InfoPage : Page
{
    public InfoViewModel ViewModel { get; }

    public InfoPage()
    {
        ViewModel = App.GetService<InfoViewModel>();
        InitializeComponent();
    }

    private async void CopyMessageButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: InfoItemViewModel item } button) return;
        DataPackage package = new();
        package.SetText(item.CopyText);
        Clipboard.SetContent(package);

        if (button.Content is FontIcon icon)
        {
            string originalGlyph = icon.Glyph;
            icon.Glyph = "\uE73E";
            await Task.Delay(1200);
            if (button.IsLoaded)
                icon.Glyph = originalGlyph;
        }
    }
}
