using System.Collections.ObjectModel;
using System.Drawing;
using CommunityToolkit.Mvvm.ComponentModel;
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
    [ObservableProperty] private ObservableCollection<AnnualReportTagPairViewModel> _tagPairs = [];
    [ObservableProperty] private bool _hasTagPairs;
    [ObservableProperty] private string _untaggedText = string.Empty;
    [ObservableProperty] private string _metadataNote = string.Empty;
    [ObservableProperty] private bool _showWordCloud;
    [ObservableProperty] private Canvas? _wordCloudCanvas;
    [ObservableProperty] private bool _isWordTipOpen;
    [ObservableProperty] private FrameworkElement? _wordTipTarget;
    [ObservableProperty] private TextBlock _wordTipContent = new();
    [ObservableProperty] private bool _hasWordCloudData;
    [ObservableProperty] private string _wordCloudEmptyText = string.Empty;

    private DispatcherTimer? _copiedTipCloseTimer;
    private Canvas? _subscribedCanvas;
    private bool _dataReady;

    public override void OnNavigatedTo(object parameter)
    {
        base.OnNavigatedTo(parameter);
        InitializeTimers();
        _dataReady = true;
        if (ShowWordCloud)
            GenerateWordCloud();
    }

    public override void OnNavigatedFrom()
    {
        _dataReady = false;
        _copiedTipCloseTimer?.Stop();
        IsWordTipOpen = false;
        if (_subscribedCanvas is not null)
            _subscribedCanvas.ActualThemeChanged -= OnWordCloudThemeChanged;
        _subscribedCanvas = null;
        base.OnNavigatedFrom();
    }

    protected override void ApplyResult(AnnualReportResult? result)
    {
        base.ApplyResult(result);
        Tags = new ObservableCollection<AnnualReportTagViewModel>();
        TagPairs = new ObservableCollection<AnnualReportTagPairViewModel>();
        HasTagPairs = false;
        UntaggedText = string.Empty;
        MetadataNote = "AnnualReportPage_CurrentMetadataNote".GetLocalized();
        WordCloudEmptyText = "AnnualReportPage_WordCloudEmpty".GetLocalized();
        HasWordCloudData = false;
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

        foreach (ReportTagPairStat pair in result.Taste.TagPairs.Take(12))
        {
            TagPairs.Add(new AnnualReportTagPairViewModel(
                pair.TagA,
                pair.TagB,
                "AnnualReportPage_GamesCount".GetLocalized(pair.GameCount)));
        }

        UntaggedText = "AnnualReportPage_UntaggedGames".GetLocalized(result.Taste.UntaggedGameCount);
        HasTagPairs = TagPairs.Count > 0;
        HasWordCloudData = Tags.Count > 0;
        if (ShowWordCloud && _dataReady)
            GenerateWordCloud();
    }

    partial void OnShowWordCloudChanged(bool value)
    {
        if (value && _dataReady)
            GenerateWordCloud();
    }

    partial void OnWordCloudCanvasChanged(Canvas? value)
    {
        if (_subscribedCanvas is not null)
            _subscribedCanvas.ActualThemeChanged -= OnWordCloudThemeChanged;
        _subscribedCanvas = value;
        if (value is not null)
            value.ActualThemeChanged += OnWordCloudThemeChanged;
        if (value is not null && ShowWordCloud && _dataReady)
            GenerateWordCloud();
    }

    private void OnWordCloudThemeChanged(FrameworkElement sender, object args)
    {
        if (ShowWordCloud)
            GenerateWordCloud();
    }

    private void InitializeTimers()
    {
        _copiedTipCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _copiedTipCloseTimer.Tick += (_, _) =>
        {
            IsWordTipOpen = false;
            _copiedTipCloseTimer.Stop();
        };
    }

    private void GenerateWordCloud()
    {
        if (WordCloudCanvas is null || !HasWordCloudData)
            return;

        WordCloudCanvas.Children.Clear();
        List<ReportTagStat> words = Tags
            .Select(tag => tag.Stat)
            .OrderByDescending(tag => tag.GameCount)
            .ThenByDescending(tag => tag.Minutes)
            .ThenBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
            .Take(80)
            .ToList();
        WordCloudInput input = new(words.Select(word => new WordCloudEntry(word.Name, word.GameCount)))
        {
            Width = 1000,
            Height = 520,
            MinFontSize = 14,
            MaxFontSize = 56,
            ItemMargin = 4
        };

        bool isDark = WordCloudCanvas.ActualTheme == ElementTheme.Dark;
        Windows.UI.Color defaultColor = GetThemeColor("SystemControlForegroundBaseMediumBrush",
            isDark ? Colors.White : Colors.Black);
        Windows.UI.Color accentColor = GetThemeColor("SystemControlForegroundAccentBrush", defaultColor);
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
        SpiralLayout layout = new(input);
        WordCloudGenerator<SKBitmap> generator = new(input, engine, layout, colorizer);

        foreach ((LayoutItem item, double fontSize) in generator.Arrange())
        {
            Border wordBorder = new()
            {
                Background = new SolidColorBrush(Colors.Transparent),
                Child = new TextBlock
                {
                    Text = item.Entry.Word,
                    FontSize = fontSize,
                    Foreground = new SolidColorBrush(ToWindowsColor(colorizer.GetColor(item) ?? ToDrawingColor(defaultColor))),
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Microsoft YaHei")
                }
            };
            Canvas.SetLeft(wordBorder, item.Location.X);
            Canvas.SetTop(wordBorder, item.Location.Y);
            ToolTipService.SetToolTip(wordBorder, "AnnualReportPage_WordTipContent".GetLocalized(
                item.Entry.Word,
                "AnnualReportPage_GamesCount".GetLocalized(item.Entry.Count)));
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
            WordCloudCanvas.Children.Add(wordBorder);
        }
    }

    private static Windows.UI.Color GetThemeColor(string key, Windows.UI.Color fallback)
    {
        return Application.Current?.Resources[key] is SolidColorBrush brush ? brush.Color : fallback;
    }

    private static Color ToDrawingColor(Windows.UI.Color color)
    {
        return Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    private static Windows.UI.Color ToWindowsColor(Color color)
    {
        return Windows.UI.Color.FromArgb(color.A, color.R, color.G, color.B);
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
