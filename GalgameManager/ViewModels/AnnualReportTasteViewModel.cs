using System.Collections.ObjectModel;
using System.Drawing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Helpers;
using GalgameManager.Models;
using KnowledgePicker.WordCloud;
using KnowledgePicker.WordCloud.Coloring;
using KnowledgePicker.WordCloud.Drawing;
using KnowledgePicker.WordCloud.Layouts;
using KnowledgePicker.WordCloud.Primitives;
using KnowledgePicker.WordCloud.Sizers;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using Windows.ApplicationModel.DataTransfer;

namespace GalgameManager.ViewModels;

public partial class AnnualReportTasteViewModel : AnnualReportSubPageViewModelBase
{
    [ObservableProperty] private ObservableCollection<AnnualReportTagViewModel> _tags = [];
    [ObservableProperty] private string _untaggedText = string.Empty;
    [ObservableProperty] private string _metadataNote = string.Empty;
    [ObservableProperty] private bool _showWordCloud = true;
    [ObservableProperty] private Canvas? _wordCloudCanvas;
    [ObservableProperty] private bool _isWordTipOpen;
    [ObservableProperty] private FrameworkElement? _wordTipTarget;
    [ObservableProperty] private TextBlock _wordTipContent = new();
    [ObservableProperty] private bool _hasWordCloudData;
    [ObservableProperty] private string _wordCloudEmptyText = string.Empty;

    private DispatcherTimer? _copiedTipCloseTimer;
    private DispatcherTimer? _wordCloudResizeTimer;
    private Canvas? _subscribedCanvas;
    private bool _dataReady;

    /// <summary>页面注入的 ThemeResource 颜色探针（TaiMutedTextBrush / TaiPrimaryTextBrush）。</summary>
    internal FrameworkElement? WordCloudDefaultColorProbe { get; set; }

    internal FrameworkElement? WordCloudAccentColorProbe { get; set; }

    public override void OnNavigatedTo(object parameter)
    {
        base.OnNavigatedTo(parameter);
        InitializeTimers();
        _dataReady = true;
        UpdateViewControls();
        ScheduleWordCloudGeneration();
    }

    public override void OnNavigatedFrom()
    {
        _dataReady = false;
        _copiedTipCloseTimer?.Stop();
        _wordCloudResizeTimer?.Stop();
        ClearWordCloud();
        Context?.Navigator.SetHeaderAction(null);
        Context?.Navigator.ClearWordCloudToggle();
        base.OnNavigatedFrom();
    }

    [RelayCommand]
    private void ShowTagList() => ShowWordCloud = false;

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Tags = new ObservableCollection<AnnualReportTagViewModel>();
        UntaggedText = string.Empty;
        MetadataNote = "AnnualReportPage_CurrentMetadataNote".GetLocalized();
        WordCloudEmptyText = "AnnualReportPage_WordCloudEmpty".GetLocalized();
        HasWordCloudData = false;
        ClearWordCloud();
        if (result is null)
            return;

        int maxCount = result.Taste.Tags.DefaultIfEmpty().Max(tag => tag?.GameCount ?? 0);
        foreach (ReportTagStat tag in result.Taste.Tags)
        {
            Tags.Add(new AnnualReportTagViewModel(tag, Context.Navigator)
            {
                BarValue = maxCount > 0 ? (double)tag.GameCount / maxCount * 100 : 0
            });
        }

        UntaggedText = "AnnualReportPage_UntaggedGames".GetLocalized(result.Taste.UntaggedGameCount);
        HasWordCloudData = Tags.Count > 0;
        ScheduleWordCloudGeneration();
    }

    partial void OnShowWordCloudChanged(bool value)
    {
        UpdateViewControls();
        ScheduleWordCloudGeneration();
    }

    partial void OnWordCloudCanvasChanged(Canvas? value)
    {
        if (ReferenceEquals(_subscribedCanvas, value))
            return;

        if (_subscribedCanvas is not null)
        {
            _subscribedCanvas.ActualThemeChanged -= OnWordCloudThemeChanged;
            _subscribedCanvas.SizeChanged -= OnWordCloudSizeChanged;
        }

        _subscribedCanvas = value;
        if (value is not null)
        {
            value.ActualThemeChanged += OnWordCloudThemeChanged;
            value.SizeChanged += OnWordCloudSizeChanged;
        }

        ScheduleWordCloudGeneration();
    }

    private void OnWordCloudSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ScheduleWordCloudGeneration();
    }

    private void OnWordCloudThemeChanged(FrameworkElement sender, object args)
    {
        ScheduleWordCloudGeneration();
    }

    private void UpdateViewControls()
    {
        if (!_dataReady || Context is null)
            return;

        if (ShowWordCloud)
        {
            Context.Navigator.SetHeaderAction(ShowTagListCommand);
            Context.Navigator.ClearWordCloudToggle();
        }
        else
        {
            Context.Navigator.SetHeaderAction(null);
            Context.Navigator.SetWordCloudToggle(true, false, SetWordCloudView);
        }
    }

    private void SetWordCloudView(bool value) => ShowWordCloud = value;

    private void InitializeTimers()
    {
        if (_copiedTipCloseTimer is null)
        {
            _copiedTipCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _copiedTipCloseTimer.Tick += (_, _) =>
            {
                IsWordTipOpen = false;
                _copiedTipCloseTimer.Stop();
            };
        }

        if (_wordCloudResizeTimer is null)
        {
            _wordCloudResizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _wordCloudResizeTimer.Tick += OnWordCloudResizeTick;
        }
    }

    private void OnWordCloudResizeTick(object? sender, object e)
    {
        _wordCloudResizeTimer?.Stop();
        GenerateWordCloud();
    }

    private void ScheduleWordCloudGeneration()
    {
        if (_wordCloudResizeTimer is null)
            return;

        _wordCloudResizeTimer.Stop();
        if (!ShowWordCloud || !_dataReady || !HasWordCloudData)
        {
            ClearWordCloud();
            return;
        }

        _wordCloudResizeTimer.Start();
    }

    private void ClearWordCloud()
    {
        IsWordTipOpen = false;
        WordTipTarget = null;
        WordCloudCanvas?.Children.Clear();
    }

    private void GenerateWordCloud()
    {
        if (WordCloudCanvas is null || !ShowWordCloud || !_dataReady || !HasWordCloudData)
        {
            ClearWordCloud();
            return;
        }

        double width = WordCloudCanvas.ActualWidth;
        double height = WordCloudCanvas.ActualHeight;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            ClearWordCloud();
            return;
        }

        ClearWordCloud();
        List<ReportTagStat> words = Tags
            .Select(tag => tag.Stat)
            .OrderByDescending(tag => tag.GameCount)
            .ThenByDescending(tag => tag.Minutes)
            .ThenBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
            .Take(80)
            .ToList();
        int maxFontSize = (int)Math.Clamp(Math.Min(width, height) * 0.2, 24, 56);
        WordCloudInput input = new(words.Select(word => new WordCloudEntry(word.Name, word.GameCount)))
        {
            Width = Math.Max(1, (int)Math.Floor(width)),
            Height = Math.Max(1, (int)Math.Floor(height)),
            MinFontSize = 14,
            MaxFontSize = maxFontSize,
            ItemMargin = 4
        };

        FrameworkElement? root = App.MainWindow?.Content as FrameworkElement;
        bool isDark = AnnualReportSubPageHeatmapViewModel.ResolveTheme(
            WordCloudCanvas is { IsLoaded: true },
            WordCloudCanvas?.ActualTheme ?? ElementTheme.Default,
            root?.RequestedTheme,
            root?.ActualTheme) == ElementTheme.Dark;
        SolidColorBrush? defaultProbeBrush = GetProbeBrush(WordCloudDefaultColorProbe);
        SolidColorBrush? accentProbeBrush = GetProbeBrush(WordCloudAccentColorProbe);
        (Windows.UI.Color defaultColor, Windows.UI.Color accentColor) = ResolveWordCloudColors(
            isDark, defaultProbeBrush?.Color, accentProbeBrush?.Color);
        HashSet<string> accentWords = words.Take(12)
            .Select(word => word.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        AnnualReportWordCloudColorizer colorizer = new(
            ToDrawingColor(defaultColor),
            ToDrawingColor(accentColor),
            accentWords);

        using SKTypeface typeface = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Normal);
        LogSizer sizer = new(input);
        using SkGraphicEngine engine = new(sizer, input, typeface);
        AnnualReportSpiralLayout layout = new(input);
        WordCloudGenerator<SKBitmap> generator = new(input, engine, layout, colorizer);

        foreach ((LayoutItem item, double fontSize) in generator.Arrange())
        {
            bool isAccentWord = accentWords.Contains(item.Entry.Word);
            Microsoft.UI.Xaml.Media.Brush foreground = (isAccentWord ? accentProbeBrush : defaultProbeBrush)
                               ?? new SolidColorBrush(ToWindowsColor(
                                   colorizer.GetColor(item) ?? ToDrawingColor(defaultColor)));
            Border wordBorder = new()
            {
                Background = new SolidColorBrush(Colors.Transparent),
                Child = new TextBlock
                {
                    Text = item.Entry.Word,
                    FontSize = fontSize,
                    Foreground = foreground,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Microsoft YaHei")
                }
            };
            Canvas.SetLeft(wordBorder, item.Location.X);
            Canvas.SetTop(wordBorder, item.Location.Y);
            StackPanel tipContent = new()
            {
                Spacing = 4,
                MaxWidth = 360
            };
            tipContent.Children.Add(new TextBlock
            {
                Text = item.Entry.Word,
                TextWrapping = TextWrapping.Wrap
            });
            tipContent.Children.Add(new TextBlock
            {
                Text = "AnnualReportPage_WordTipContent".GetLocalized(item.Entry.Count),
                TextWrapping = TextWrapping.Wrap
            });
            ToolTipService.SetToolTip(wordBorder, new ToolTip { Content = tipContent });
            wordBorder.PointerPressed += (_, _) =>
            {
                DataPackage package = new();
                package.SetText(item.Entry.Word);
                Clipboard.SetContent(package);
                _copiedTipCloseTimer?.Stop();
                WordTipContent.Text = "AnnualReportPage_WordCopied".GetLocalized(item.Entry.Word);
                WordTipTarget = wordBorder;
                IsWordTipOpen = true;
                _copiedTipCloseTimer?.Start();
            };
            WordCloudCanvas?.Children.Add(wordBorder);
        }
    }

    private static SolidColorBrush? GetProbeBrush(FrameworkElement? probe) =>
        (probe as Microsoft.UI.Xaml.Shapes.Rectangle)?.Fill as SolidColorBrush;

    /// <summary>
    /// 解析词云默认色与高亮色：优先使用页面 ThemeResource 探针的真实颜色，
    /// 探针缺失时按明暗主题回退到 DesignTokens 的对应色值。
    /// </summary>
    internal static (Windows.UI.Color Default, Windows.UI.Color Accent) ResolveWordCloudColors(
        bool isDark,
        Windows.UI.Color? probeDefault,
        Windows.UI.Color? probeAccent)
    {
        Windows.UI.Color defaultFallback = isDark
            ? Windows.UI.Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA)
            : Windows.UI.Color.FromArgb(0xFF, 0x71, 0x71, 0x7A);
        Windows.UI.Color accentFallback = isDark
            ? Windows.UI.Color.FromArgb(0xFF, 0x2D, 0xD4, 0xBF)
            : Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x76, 0x6E);
        return (probeDefault ?? defaultFallback, probeAccent ?? accentFallback);
    }

    private static Color ToDrawingColor(Windows.UI.Color color)
    {
        return Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    private static Windows.UI.Color ToWindowsColor(Color color)
    {
        return Windows.UI.Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    private sealed class AnnualReportSpiralLayout(WordCloudInput wordCloud) : SpiralLayout(wordCloud), ILayout
    {
        public new int Arrange(IEnumerable<WordCloudEntry> entries, IGraphicEngine engine)
        {
            foreach (WordCloudEntry entry in entries)
            {
                RectangleD measured = engine.Measure(entry.Word, entry.Count);
                // 库实现遇到首个放不下的词就停止，小窗口会因此漏掉后面所有更小的词。
                if (TryFindFreeRectangle(measured.Size, out RectangleD freeRectangle))
                    QuadTree.Insert(new LayoutItem(entry, freeRectangle.Location, measured));
            }

            return QuadTree.Count;
        }

        public override bool TryFindFreeRectangle(SizeD size, out RectangleD foundRectangle)
        {
            foundRectangle = RectangleD.Empty;
            double alpha = size.Height * size.Width;
            const double stepAlpha = Math.PI / 60;
            const double pointsOnSpiral = 500;

            for (int pointIndex = 0; pointIndex < pointsOnSpiral; pointIndex++)
            {
                double dx = pointIndex / pointsOnSpiral * Math.Sin(alpha) * Center.X;
                double dy = pointIndex / pointsOnSpiral * Math.Cos(alpha) * Center.Y;
                foundRectangle = new RectangleD(Center.X + dx - size.Width / 2,
                    Center.Y + dy - size.Height / 2, size.Width, size.Height);
                alpha += stepAlpha;

                // 库实现遇到首个越界采样点就退出，部分画布尺寸会因此只排出一个词。
                if (!IsInsideSurface(foundRectangle))
                    continue;
                if (!IsTaken(foundRectangle))
                    return true;
            }

            return false;
        }

        public override ILayout Clone() => new AnnualReportSpiralLayout(WordCloud);
    }

    private sealed class AnnualReportWordCloudColorizer(Color defaultColor, Color accentColor,
        IReadOnlySet<string> accentWords) : IColorizer
    {
        public Color? GetColor(LayoutItem item)
        {
            return accentWords.Contains(item.Entry.Word) ? accentColor : defaultColor;
        }
    }
}
