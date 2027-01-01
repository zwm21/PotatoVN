using GalgameManager.Helpers;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GalgameManager.Views.Control;

/// <summary>配色预设可视化预览卡片：用纯 WinUI 矩形绘制迷你柱状色板。</summary>
public sealed partial class PalettePreviewCard : UserControl
{
    private static readonly double[] BarHeights = [14, 26, 18, 32, 22, 30, 16, 28, 20, 24];

    public string PaletteId
    {
        get => (string)GetValue(PaletteIdProperty);
        set => SetValue(PaletteIdProperty, value);
    }

    public static readonly DependencyProperty PaletteIdProperty =
        DependencyProperty.Register(nameof(PaletteId), typeof(string), typeof(PalettePreviewCard),
            new PropertyMetadata(ThemePaletteCatalog.DefaultId, OnVisualPropertyChanged));

    public string DisplayName
    {
        get => (string)GetValue(DisplayNameProperty);
        set => SetValue(DisplayNameProperty, value);
    }

    public static readonly DependencyProperty DisplayNameProperty =
        DependencyProperty.Register(nameof(DisplayName), typeof(string), typeof(PalettePreviewCard),
            new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(PalettePreviewCard),
            new PropertyMetadata(false, OnSelectionChanged));

    public event EventHandler? PaletteSelected;

    private bool _previewDirty = true;

    public PalettePreviewCard()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        ActualThemeChanged += (_, _) => UpdatePreview();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PalettePreviewCard card) card.UpdatePreview();
    }

    private static void OnSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PalettePreviewCard card) card.UpdateSelectionVisual();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_previewDirty) UpdatePreview();
        UpdateSelectionVisual();
    }

    private void RootButton_OnClick(object sender, RoutedEventArgs e) => PaletteSelected?.Invoke(this, EventArgs.Empty);

    private void UpdateSelectionVisual()
    {
        if (RootButton is null || PrimaryProbe is null || CardBorderProbe is null) return;
        RootButton.BorderBrush = IsSelected ? PrimaryProbe.Fill : CardBorderProbe.Fill;
        RootButton.BorderThickness = new Thickness(IsSelected ? 2 : 1);
    }

    private void UpdatePreview()
    {
        if (PreviewHost is null) return;
        if (!IsLoaded)
        {
            _previewDirty = true;
            return;
        }
        _previewDirty = false;
        NameText.Text = string.IsNullOrWhiteSpace(DisplayName)
            ? ThemePaletteCatalog.Get(PaletteId).DisplayName
            : DisplayName;

        bool isDark = ActualTheme == ElementTheme.Dark;
        ThemePaletteColors colors = ThemePaletteCatalog.Resolve(PaletteId, isDark);
        SubtitleText.Text = ThemePaletteCatalog.GetSubtitle(PaletteId, isDark);
        PreviewHost.Background = Brush(colors.Card);
        PreviewHost.BorderBrush = Brush(colors.CardBorder);
        PreviewHost.BorderThickness = new Thickness(1);

        StackPanel bars = new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        for (int i = 0; i < BarHeights.Length; i++)
        {
            string hex = i < colors.ChartColors.Count
                ? colors.ChartColors[i]
                : colors.Accent;
            bars.Children.Add(new Border
            {
                Width = 5,
                Height = BarHeights[i],
                CornerRadius = new CornerRadius(1.5),
                Background = Brush(hex),
            });
        }
        // 末尾补一根 Accent 竖条，突出当前预设主色。
        bars.Children.Add(new Border
        {
            Width = 5,
            Height = 34,
            CornerRadius = new CornerRadius(1.5),
            Background = Brush(colors.Accent),
        });

        Grid host = new();
        host.Children.Add(bars);
        PreviewHost.Child = host;
    }

    private static SolidColorBrush Brush(string hex)
    {
        ThemeRgbColor color = ThemePaletteCatalog.ParseHex(hex);
        return new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    }
}
