using System.Collections.Generic;
using System.Linq;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Views.Dialog;

public sealed partial class BatchChangePlayStatusDialog : ContentDialog
{
    public bool Canceled { get; private set; }
    public bool UploadToBgm { get; private set; }
    public bool UploadToVndb { get; private set; }
    public bool PrivateComment { get; private set; }
    public PlayType SelectedPlayType { get; private set; } = PlayType.None;
    public int SelectedRate { get; private set; }
    public IList<Galgame> SelectedGalgames { get; } = new List<Galgame>();

    private readonly List<string> _playStatusList = PlayTypeHelper.CreateLocalizedPlayStatusList();
    private readonly PlayType _defaultPlayType;

    public BatchChangePlayStatusDialog(IEnumerable<Galgame> galgames, string title, PlayType defaultPlayType)
    {
        InitializeComponent();
        RequestedTheme = App.MainWindow?.Content is FrameworkElement element ? element.RequestedTheme : RequestedTheme;
        XamlRoot = App.MainWindow!.Content.XamlRoot;
        PrimaryButtonText = "Yes".GetLocalized();
        SecondaryButtonText = "Cancel".GetLocalized();
        Title = title;
        _defaultPlayType = defaultPlayType;
        if (App.MainWindow is not null)
            LayoutRoot.Width = App.MainWindow.Bounds.Width * 0.4;
        foreach (var game in galgames)
            SelectedGalgames.Add(game);
        DataContext = this;

        PrimaryButtonClick += (_, _) =>
        {
            UploadToBgm = BgmCheckBox.IsChecked ?? false;
            UploadToVndb = VndbCheckBox.IsChecked ?? false;
            PrivateComment = PrivateCheckBox.IsChecked ?? false;
            SelectedPlayType = PlayStatusBox.SelectedItem?.ToString()?.CastToPlayTyped() ?? PlayType.None;
            SelectedRate = RateBox.SelectedItem is int rate ? rate : 0;
        };
        SecondaryButtonClick += (_, _) => Canceled = true;
        Loaded += Init;

        PlayStatusBox.ItemsSource = _playStatusList;
        RateBox.ItemsSource = PlayTypeHelper.DefaultRates;
    }

    private void Init(object sender, RoutedEventArgs routedEventArgs)
    {
        Galgame? firstGame = SelectedGalgames.FirstOrDefault();
        RateBox.SelectedItem = firstGame?.MyRate ?? 0;
        PlayType tmp = _defaultPlayType != PlayType.None ? _defaultPlayType : firstGame?.PlayType ?? PlayType.None;
        tmp = tmp == PlayType.None ? PlayType.WantToPlay : tmp;
        PlayStatusBox.SelectedItem = _playStatusList.First(x => x == tmp.GetLocalized());
        PrivateCheckBox.IsChecked = firstGame?.PrivateComment ?? false;
    }
}
