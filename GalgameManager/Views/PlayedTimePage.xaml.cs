using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;

namespace GalgameManager.Views;

public sealed partial class PlayedTimePage
{
    // 136 (日期列) + 112 (时长列) + 24 (列间距) + 20 (行内边距) + 16 (滚动条与右侧留白)
    private const double NonTrackRowWidth = 308;

    public PlayedTimeViewModel ViewModel { get; }

    public PlayedTimePage()
    {
        ViewModel = App.GetService<PlayedTimeViewModel>();
        InitializeComponent();
        DataContext = ViewModel;
    }

    private void BarsScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ViewModel.UpdateBarTrackWidth(Math.Max(0, e.NewSize.Width - NonTrackRowWidth));
    }
}
