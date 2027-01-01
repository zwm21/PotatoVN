using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GalgameManager.Helpers;

/// <summary>
/// 将 <see cref="ThemePaletteCatalog"/> 的配色预设应用到 WinUI 资源。<br/>
/// 语义画刷定义在 <c>Styles/DesignTokens.xaml</c> 的 Light/Dark <c>ThemeDictionaries</c> 中，
/// 这里按预设原地更新共享 <see cref="SolidColorBrush.Color"/>，避免整页重载闪烁；
/// 同时覆盖常用 WinUI Accent 资源键，让既有按钮/开关/选中态跟随所选预设。
/// </summary>
public static class ThemePaletteHelper
{
    private const string DesignTokensFileName = "DesignTokens.xaml";
    private static string? _lastAppliedPaletteId;
    private static bool? _lastAppliedIsDark;

    private static readonly (string Key, Func<ThemePaletteColors, string> Selector)[] SemanticBrushBindings =
    [
        ("TaiBackgroundBrush", c => c.Background),
        ("TaiCardBrush", c => c.Card),
        ("TaiCardBorderBrush", c => c.CardBorder),
        ("TaiSubtleBorderBrush", c => c.SubtleBorder),
        ("TaiMutedBrush", c => c.Muted),
        ("TaiTextBrush", c => c.Text),
        ("TaiMutedTextBrush", c => c.MutedText),
        ("TaiSubtleTextBrush", c => c.SubtleText),
        ("TaiHoverBrush", c => c.Hover),
        ("TaiHoverStrongBrush", c => c.HoverStrong),
        ("TaiPillActiveBrush", c => c.PillActive),
        ("TaiPrimaryBrush", c => c.Primary),
        ("TaiPrimarySoftBrush", c => c.PrimarySoft),
        ("TaiPrimaryTextBrush", c => c.PrimaryText),
        ("TaiPrimaryForegroundBrush", c => c.PrimaryForeground),
        ("TaiCoralBrush", c => c.Coral),
        ("TaiSuccessBrush", c => c.Success),
        ("TaiWarningBrush", c => c.Warning),
        ("TaiDestructiveBrush", c => c.Destructive),
        ("TaiHeat0Brush", c => c.Heat0),
        ("TaiHeat1Brush", c => c.Heat1),
        ("TaiHeat2Brush", c => c.Heat2),
        ("TaiHeat3Brush", c => c.Heat3),
        ("TaiHeat4Brush", c => c.Heat4),
        ("TaiChart1Brush", c => c.Chart1),
        ("TaiChart2Brush", c => c.Chart2),
        ("TaiChart3Brush", c => c.Chart3),
        ("TaiChart4Brush", c => c.Chart4),
        ("TaiChart5Brush", c => c.Chart5),
        ("TaiChart6Brush", c => c.Chart6),
        ("TaiChart7Brush", c => c.Chart7),
        ("TaiChart8Brush", c => c.Chart8),
    ];

    private static readonly (string Key, Func<ThemePaletteColors, string> Selector)[] AccentBrushBindings =
    [
        ("AccentFillColorDefaultBrush", c => c.Primary),
        ("AccentFillColorSecondaryBrush", c => c.Primary),
        ("AccentFillColorTertiaryBrush", c => c.Primary),
        ("AccentFillColorDisabledBrush", c => c.Muted),
        ("AccentTextFillColorPrimaryBrush", c => c.PrimaryForeground),
        ("AccentTextFillColorSecondaryBrush", c => c.PrimaryForeground),
        ("AccentTextFillColorTertiaryBrush", c => c.PrimaryForeground),
        ("ToggleSwitchFillOn", c => c.Primary),
        ("ToggleSwitchFillOnPointerOver", c => c.Primary),
        ("ToggleSwitchFillOnPressed", c => c.Primary),
        ("ToggleSwitchFillOnDisabled", c => c.Muted),
        ("SystemControlHighlightAccentBrush", c => c.Primary),
        ("SystemControlForegroundAccentBrush", c => c.PrimaryText),
        ("SystemControlBackgroundAccentBrush", c => c.Primary),
    ];

    /// <summary>
    /// 应用指定配色预设；<paramref name="theme"/> 为 <see cref="ElementTheme.Default"/> 时
    /// 按当前窗口实际明暗（回退到应用主题）解析。
    /// </summary>
    public static void Apply(ElementTheme theme, string? paletteId = null)
    {
        try
        {
            ThemePaletteDefinition definition = ThemePaletteCatalog.Get(paletteId);
            bool paletteChanged = !string.Equals(_lastAppliedPaletteId, definition.Id, StringComparison.Ordinal);
            bool isDark = ResolveIsDark(theme);
            bool darkChanged = _lastAppliedIsDark != isDark;
            if (!paletteChanged && !darkChanged) return;

            if (paletteChanged)
            {
                ResourceDictionary? tokens = FindDesignTokensDictionary();
                if (tokens is not null)
                {
                    UpdateThemeDictionary(tokens, "Light", definition.Light);
                    UpdateThemeDictionary(tokens, "Dark", definition.Dark);
                    _lastAppliedPaletteId = definition.Id;
                }
            }

            if (paletteChanged || darkChanged)
            {
                ThemePaletteColors active = isDark ? definition.Dark : definition.Light;
                ApplyAccentColors(active);
                ApplyAccentBrushes(active);
            }
            _lastAppliedIsDark = isDark;
        }
        catch
        {
            // 换肤属于最佳努力路径：任何资源查找失败都不能影响主题切换/启动流程。
        }
    }

    /// <summary>把 <see cref="ElementTheme.Default"/> 解析为当前实际明暗。</summary>
    public static bool ResolveIsDark(ElementTheme theme)
    {
        if (theme == ElementTheme.Dark) return true;
        if (theme == ElementTheme.Light) return false;
        if (App.MainWindow?.Content is FrameworkElement root)
            return root.ActualTheme == ElementTheme.Dark;
        return Application.Current?.RequestedTheme == ApplicationTheme.Dark;
    }

    private static ResourceDictionary? FindDesignTokensDictionary()
    {
        ResourceDictionary? root = Application.Current?.Resources;
        if (root is null) return null;
        foreach (ResourceDictionary dictionary in root.MergedDictionaries)
        {
            string? source = dictionary.Source?.OriginalString;
            if (source is not null &&
                source.EndsWith(DesignTokensFileName, StringComparison.OrdinalIgnoreCase))
                return dictionary;
        }
        return null;
    }

    private static void UpdateThemeDictionary(ResourceDictionary tokens, string themeKey, ThemePaletteColors colors)
    {
        if (!tokens.ThemeDictionaries.TryGetValue(themeKey, out object? value) ||
            value is not ResourceDictionary dictionary)
            return;

        foreach ((string key, Func<ThemePaletteColors, string> selector) in SemanticBrushBindings)
            SetBrush(dictionary, key, ToColor(selector(colors)));
        foreach ((string key, Func<ThemePaletteColors, string> selector) in AccentBrushBindings)
            SetBrush(dictionary, key, ToColor(selector(colors)));
    }

    private static void SetBrush(ResourceDictionary dictionary, string key, Color color)
    {
        if (dictionary.TryGetValue(key, out object? value) && value is SolidColorBrush brush)
        {
            if (!SameColor(brush.Color, color))
                brush.Color = color;
            return;
        }
        dictionary[key] = new SolidColorBrush(color);
    }

    private static void ApplyAccentColors(ThemePaletteColors colors)
    {
        Color primary = ToColor(colors.Primary);
        SetAppColor("SystemAccentColor", primary);
        SetAppColor("SystemAccentColorLight1", ToColor(ThemePaletteCatalog.Mix(colors.Primary, "#FFFFFF", 0.10)));
        SetAppColor("SystemAccentColorLight2", ToColor(ThemePaletteCatalog.Mix(colors.Primary, "#FFFFFF", 0.20)));
        SetAppColor("SystemAccentColorLight3", ToColor(ThemePaletteCatalog.Mix(colors.Primary, "#FFFFFF", 0.30)));
        SetAppColor("SystemAccentColorDark1", ToColor(ThemePaletteCatalog.Mix(colors.Primary, "#000000", 0.10)));
        SetAppColor("SystemAccentColorDark2", ToColor(ThemePaletteCatalog.Mix(colors.Primary, "#000000", 0.20)));
        SetAppColor("SystemAccentColorDark3", ToColor(ThemePaletteCatalog.Mix(colors.Primary, "#000000", 0.30)));
    }

    private static void ApplyAccentBrushes(ThemePaletteColors colors)
    {
        ResourceDictionary? resources = Application.Current?.Resources;
        if (resources is null) return;
        foreach ((string key, Func<ThemePaletteColors, string> selector) in AccentBrushBindings)
        {
            Color color = ToColor(selector(colors));
            if (resources.TryGetValue(key, out object? value) && value is SolidColorBrush brush)
            {
                if (!SameColor(brush.Color, color))
                    brush.Color = color;
            }
            else
            {
                resources[key] = new SolidColorBrush(color);
            }
        }
    }

    private static void SetAppColor(string key, Color color)
    {
        ResourceDictionary? resources = Application.Current?.Resources;
        if (resources is null) return;
        if (resources.TryGetValue(key, out object? value) && value is Color existing && SameColor(existing, color))
            return;
        resources[key] = color;
    }

    private static bool SameColor(Color left, Color right) =>
        left.A == right.A && left.R == right.R && left.G == right.G && left.B == right.B;

    private static Color ToColor(string hex)
    {
        ThemeRgbColor color = ThemePaletteCatalog.ParseHex(hex);
        return Color.FromArgb(color.A, color.R, color.G, color.B);
    }
}
