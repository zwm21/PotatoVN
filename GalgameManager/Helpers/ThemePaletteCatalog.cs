using System.Globalization;

namespace GalgameManager.Helpers;

/// <summary>不依赖 WinRT 的 ARGB 颜色值，供纯托管配色目录与单测使用。</summary>
public readonly record struct ThemeRgbColor(byte A, byte R, byte G, byte B);

/// <summary>某一主题（Light/Dark）下的一整套语义颜色（Hex 字符串）。</summary>
public sealed record ThemePaletteColors
{
    public required string Background { get; init; }
    public required string Card { get; init; }
    public required string CardBorder { get; init; }
    public required string SubtleBorder { get; init; }
    public required string Muted { get; init; }
    public required string Text { get; init; }
    public required string MutedText { get; init; }
    public required string SubtleText { get; init; }
    public required string PillActive { get; init; }

    public required string Primary { get; init; }
    public required string PrimaryForeground { get; init; }
    public required string PrimaryText { get; init; }
    public required string Coral { get; init; }
    public required string Success { get; init; }
    public required string Warning { get; init; }
    public required string Destructive { get; init; }

    public required string Heat0 { get; init; }
    public required string Heat1 { get; init; }
    public required string Heat2 { get; init; }
    public required string Heat3 { get; init; }
    public required string Heat4 { get; init; }

    public required string Chart1 { get; init; }
    public required string Chart2 { get; init; }
    public required string Chart3 { get; init; }
    public required string Chart4 { get; init; }
    public required string Chart5 { get; init; }
    public required string Chart6 { get; init; }
    public required string Chart7 { get; init; }
    public required string Chart8 { get; init; }

    /// <summary>Accent 色别名（与主色一致）。</summary>
    public string Accent => Primary;

    /// <summary>8 色图表色板，供预览卡片与图表使用。</summary>
    public IReadOnlyList<string> ChartColors => [Chart1, Chart2, Chart3, Chart4, Chart5, Chart6, Chart7, Chart8];

    public string Hover => ThemePaletteCatalog.WithAlpha(Text, 0.045);
    public string HoverStrong => ThemePaletteCatalog.WithAlpha(Text, 0.08);
    public string PrimarySoft => ThemePaletteCatalog.WithAlpha(Primary, 0.12);
}

/// <summary>一套配色预设：ID、展示名与 Light/Dark 两套颜色。</summary>
public sealed record ThemePaletteDefinition(string Id, string DisplayName, ThemePaletteColors Light,
    ThemePaletteColors Dark);

/// <summary>
/// 控制台/全局配色预设目录。纯托管、零 WinRT、零反射，可被单测直接覆盖。<br/>
/// 6 套预设均给出 Light/Dark 两套 Hex；未知 ID 一律安全回落到 <see cref="DefaultId"/>。
/// </summary>
public static class ThemePaletteCatalog
{
    public const string DefaultId = "Default";

    private static readonly ThemePaletteDefinition DefaultPalette = new(DefaultId, "Default (Tai)",
        new ThemePaletteColors
        {
            Background = "#F6F6F7",
            Card = "#FFFFFF",
            CardBorder = "#E6E6E9",
            SubtleBorder = "#EFEFF1",
            Muted = "#F1F1F3",
            Text = "#18181B",
            MutedText = "#71717A",
            SubtleText = "#A1A1AA",
            PillActive = "#FFFFFF",
            Primary = "#0D9488",
            PrimaryForeground = "#FFFFFF",
            PrimaryText = "#0F766E",
            Coral = "#FF6B57",
            Success = "#16A34A",
            Warning = "#D97706",
            Destructive = "#DC2626",
            Heat0 = "#F1F1F3",
            Heat1 = "#CCFBF1",
            Heat2 = "#5EEAD4",
            Heat3 = "#14B8A6",
            Heat4 = "#0F766E",
            Chart1 = "#0D9488",
            Chart2 = "#8B5CF6",
            Chart3 = "#F59E0B",
            Chart4 = "#0EA5E9",
            Chart5 = "#F43F5E",
            Chart6 = "#84CC16",
            Chart7 = "#F97316",
            Chart8 = "#64748B",
        },
        new ThemePaletteColors
        {
            Background = "#0B0B0D",
            Card = "#131316",
            CardBorder = "#26262B",
            SubtleBorder = "#1E1E22",
            Muted = "#1F1F23",
            Text = "#F4F4F5",
            MutedText = "#A1A1AA",
            SubtleText = "#71717A",
            PillActive = "#2A2A30",
            Primary = "#2DD4BF",
            PrimaryForeground = "#042F2E",
            PrimaryText = "#2DD4BF",
            Coral = "#FF7A66",
            Success = "#4ADE80",
            Warning = "#FBBF24",
            Destructive = "#F87171",
            Heat0 = "#1C1C20",
            Heat1 = "#113F3B",
            Heat2 = "#115E59",
            Heat3 = "#0D9488",
            Heat4 = "#2DD4BF",
            Chart1 = "#2DD4BF",
            Chart2 = "#A78BFA",
            Chart3 = "#FBBF24",
            Chart4 = "#38BDF8",
            Chart5 = "#FB7185",
            Chart6 = "#A3E635",
            Chart7 = "#FB923C",
            Chart8 = "#94A3B8",
        });

    private static readonly ThemePaletteDefinition GitHubPalette = new("GitHub", "GitHub",
        new ThemePaletteColors
        {
            Background = "#FFFFFF",
            Card = "#FFFFFF",
            CardBorder = "#D0D7DE",
            SubtleBorder = "#EAEEF2",
            Muted = "#F6F8FA",
            Text = "#1F2328",
            MutedText = "#656D76",
            SubtleText = "#8C959F",
            PillActive = "#FFFFFF",
            Primary = "#0969DA",
            PrimaryForeground = "#FFFFFF",
            PrimaryText = "#0550AE",
            Coral = "#BF3989",
            Success = "#1A7F37",
            Warning = "#9A6700",
            Destructive = "#CF222E",
            Heat0 = "#DDF4FF",
            Heat1 = "#B6E3FF",
            Heat2 = "#54AEFF",
            Heat3 = "#218BFF",
            Heat4 = "#0969DA",
            Chart1 = "#0969DA",
            Chart2 = "#8250DF",
            Chart3 = "#BF8700",
            Chart4 = "#1B7C83",
            Chart5 = "#CF222E",
            Chart6 = "#1A7F37",
            Chart7 = "#BC4C00",
            Chart8 = "#6E7781",
        },
        new ThemePaletteColors
        {
            Background = "#0D1117",
            Card = "#161B22",
            CardBorder = "#30363D",
            SubtleBorder = "#21262D",
            Muted = "#21262D",
            Text = "#E6EDF3",
            MutedText = "#8B949E",
            SubtleText = "#6E7681",
            PillActive = "#30363D",
            Primary = "#1F6FEB",
            PrimaryForeground = "#FFFFFF",
            PrimaryText = "#58A6FF",
            Coral = "#F778BA",
            Success = "#3FB950",
            Warning = "#D29922",
            Destructive = "#FF7B72",
            Heat0 = "#21262D",
            Heat1 = "#0C2D6B",
            Heat2 = "#1158C7",
            Heat3 = "#2F81F7",
            Heat4 = "#79C0FF",
            Chart1 = "#58A6FF",
            Chart2 = "#BC8CFF",
            Chart3 = "#E3B341",
            Chart4 = "#39C5CF",
            Chart5 = "#FF7B72",
            Chart6 = "#56D364",
            Chart7 = "#F0883E",
            Chart8 = "#8B949E",
        });

    private static readonly ThemePaletteDefinition OnePalette = new("One", "One",
        new ThemePaletteColors
        {
            Background = "#FAFAFA",
            Card = "#FFFFFF",
            CardBorder = "#E5E5E6",
            SubtleBorder = "#F0F0F1",
            Muted = "#F0F0F1",
            Text = "#383A42",
            MutedText = "#696C77",
            SubtleText = "#A0A1A7",
            PillActive = "#FFFFFF",
            Primary = "#4078F2",
            PrimaryForeground = "#FFFFFF",
            PrimaryText = "#2B5FC7",
            Coral = "#E45649",
            Success = "#50A14F",
            Warning = "#C18401",
            Destructive = "#E45649",
            Heat0 = "#F0F0F1",
            Heat1 = "#D6E4FF",
            Heat2 = "#A8C7FA",
            Heat3 = "#4078F2",
            Heat4 = "#2B5FC7",
            Chart1 = "#4078F2",
            Chart2 = "#A626A4",
            Chart3 = "#C18401",
            Chart4 = "#0184BC",
            Chart5 = "#E45649",
            Chart6 = "#50A14F",
            Chart7 = "#986801",
            Chart8 = "#A0A1A7",
        },
        new ThemePaletteColors
        {
            Background = "#282C34",
            Card = "#21252B",
            CardBorder = "#3E4451",
            SubtleBorder = "#353B45",
            Muted = "#353B45",
            Text = "#ABB2BF",
            MutedText = "#828997",
            SubtleText = "#5C6370",
            PillActive = "#3E4451",
            Primary = "#61AFEF",
            PrimaryForeground = "#1E2127",
            PrimaryText = "#61AFEF",
            Coral = "#E06C75",
            Success = "#98C379",
            Warning = "#E5C07B",
            Destructive = "#E06C75",
            Heat0 = "#2C313A",
            Heat1 = "#1F3A5F",
            Heat2 = "#2E5C8A",
            Heat3 = "#3D7EBF",
            Heat4 = "#61AFEF",
            Chart1 = "#61AFEF",
            Chart2 = "#C678DD",
            Chart3 = "#E5C07B",
            Chart4 = "#56B6C2",
            Chart5 = "#E06C75",
            Chart6 = "#98C379",
            Chart7 = "#D19A66",
            Chart8 = "#5C6370",
        });

    private static readonly ThemePaletteDefinition CatppuccinPalette = new("Catppuccin", "Catppuccin",
        new ThemePaletteColors
        {
            Background = "#EFF1F5",
            Card = "#F5F6FA",
            CardBorder = "#CCD0DA",
            SubtleBorder = "#DCE0E8",
            Muted = "#E6E9EF",
            Text = "#4C4F69",
            MutedText = "#6C6F85",
            SubtleText = "#9CA0B0",
            PillActive = "#FFFFFF",
            Primary = "#8839EF",
            PrimaryForeground = "#FFFFFF",
            PrimaryText = "#6C2BD9",
            Coral = "#E64553",
            Success = "#40A02B",
            Warning = "#DF8E1D",
            Destructive = "#D20F39",
            Heat0 = "#E6E9EF",
            Heat1 = "#D7C6FA",
            Heat2 = "#B98BF5",
            Heat3 = "#8839EF",
            Heat4 = "#6C2BD9",
            Chart1 = "#8839EF",
            Chart2 = "#1E66F5",
            Chart3 = "#DF8E1D",
            Chart4 = "#04A5E5",
            Chart5 = "#EA76CB",
            Chart6 = "#40A02B",
            Chart7 = "#FE640B",
            Chart8 = "#6C6F85",
        },
        new ThemePaletteColors
        {
            Background = "#1E1E2E",
            Card = "#181825",
            CardBorder = "#313244",
            SubtleBorder = "#292A3A",
            Muted = "#313244",
            Text = "#CDD6F4",
            MutedText = "#A6ADC8",
            SubtleText = "#6C7086",
            PillActive = "#45475A",
            Primary = "#CBA6F7",
            PrimaryForeground = "#1E1E2E",
            PrimaryText = "#CBA6F7",
            Coral = "#F38BA8",
            Success = "#A6E3A1",
            Warning = "#F9E2AF",
            Destructive = "#F38BA8",
            Heat0 = "#313244",
            Heat1 = "#4B3B6B",
            Heat2 = "#6E4FA3",
            Heat3 = "#9A7BE0",
            Heat4 = "#CBA6F7",
            Chart1 = "#CBA6F7",
            Chart2 = "#89B4FA",
            Chart3 = "#F9E2AF",
            Chart4 = "#89DCEB",
            Chart5 = "#F5C2E7",
            Chart6 = "#A6E3A1",
            Chart7 = "#FAB387",
            Chart8 = "#7F849C",
        });

    private static readonly ThemePaletteDefinition TokyoNightPalette = new("TokyoNight", "Tokyo Night",
        new ThemePaletteColors
        {
            Background = "#E1E2E7",
            Card = "#F5F5F7",
            CardBorder = "#C4C8DA",
            SubtleBorder = "#D9DBE5",
            Muted = "#D9DBE5",
            Text = "#3760BF",
            MutedText = "#6172B0",
            SubtleText = "#848CB5",
            PillActive = "#FFFFFF",
            Primary = "#2E7DE9",
            PrimaryForeground = "#FFFFFF",
            PrimaryText = "#1A4FBF",
            Coral = "#F52A65",
            Success = "#587539",
            Warning = "#8C6C3E",
            Destructive = "#F52A65",
            Heat0 = "#D9DBE5",
            Heat1 = "#B7C5F5",
            Heat2 = "#7C9FF0",
            Heat3 = "#2E7DE9",
            Heat4 = "#1A4FBF",
            Chart1 = "#2E7DE9",
            Chart2 = "#9854F1",
            Chart3 = "#8C6C3E",
            Chart4 = "#007197",
            Chart5 = "#F52A65",
            Chart6 = "#587539",
            Chart7 = "#B15C00",
            Chart8 = "#6172B0",
        },
        new ThemePaletteColors
        {
            Background = "#1A1B26",
            Card = "#16161E",
            CardBorder = "#3B4261",
            SubtleBorder = "#292E42",
            Muted = "#292E42",
            Text = "#C0CAF5",
            MutedText = "#9AA5CE",
            SubtleText = "#565F89",
            PillActive = "#3B4261",
            Primary = "#7AA2F7",
            PrimaryForeground = "#1A1B26",
            PrimaryText = "#7AA2F7",
            Coral = "#FF757F",
            Success = "#9ECE6A",
            Warning = "#E0AF68",
            Destructive = "#F7768E",
            Heat0 = "#292E42",
            Heat1 = "#2E3C6B",
            Heat2 = "#3D5AA8",
            Heat3 = "#5C82E6",
            Heat4 = "#7AA2F7",
            Chart1 = "#7AA2F7",
            Chart2 = "#BB9AF7",
            Chart3 = "#E0AF68",
            Chart4 = "#7DCFFF",
            Chart5 = "#F7768E",
            Chart6 = "#9ECE6A",
            Chart7 = "#FF9E64",
            Chart8 = "#565F89",
        });

    private static readonly ThemePaletteDefinition EverforestPalette = new("Everforest", "Everforest",
        new ThemePaletteColors
        {
            Background = "#F3EFDA",
            Card = "#FDF6E3",
            CardBorder = "#DDD8C4",
            SubtleBorder = "#E9E4D0",
            Muted = "#E9E4D0",
            Text = "#5C6A72",
            MutedText = "#829181",
            SubtleText = "#A6B0A0",
            PillActive = "#FDF6E3",
            Primary = "#3A7D5C",
            PrimaryForeground = "#FDF6E3",
            PrimaryText = "#2F6B4F",
            Coral = "#E66868",
            Success = "#5F8A1E",
            Warning = "#DFA000",
            Destructive = "#E66868",
            Heat0 = "#E9E4D0",
            Heat1 = "#D5E3C0",
            Heat2 = "#A7C080",
            Heat3 = "#7AA35A",
            Heat4 = "#4F7A3A",
            Chart1 = "#3A7D5C",
            Chart2 = "#7C6F9C",
            Chart3 = "#D8A657",
            Chart4 = "#5E9AA6",
            Chart5 = "#E66868",
            Chart6 = "#8DA101",
            Chart7 = "#E69875",
            Chart8 = "#859289",
        },
        new ThemePaletteColors
        {
            Background = "#2D353B",
            Card = "#343F44",
            CardBorder = "#4A555B",
            SubtleBorder = "#3D484D",
            Muted = "#3D484D",
            Text = "#D3C6AA",
            MutedText = "#9DA9A0",
            SubtleText = "#7A8478",
            PillActive = "#475258",
            Primary = "#A7C080",
            PrimaryForeground = "#232A2E",
            PrimaryText = "#A7C080",
            Coral = "#E67E80",
            Success = "#A7C080",
            Warning = "#DBBC7F",
            Destructive = "#E67E80",
            Heat0 = "#3D484D",
            Heat1 = "#4F6A4A",
            Heat2 = "#6E8F5A",
            Heat3 = "#8FAA6E",
            Heat4 = "#A7C080",
            Chart1 = "#A7C080",
            Chart2 = "#D699B6",
            Chart3 = "#DBBC7F",
            Chart4 = "#7FBBB3",
            Chart5 = "#E67E80",
            Chart6 = "#83C092",
            Chart7 = "#E69875",
            Chart8 = "#859289",
        });

    public static IReadOnlyList<ThemePaletteDefinition> All { get; } =
    [
        DefaultPalette,
        GitHubPalette,
        OnePalette,
        CatppuccinPalette,
        TokyoNightPalette,
        EverforestPalette,
    ];

    /// <summary>按 ID 查找预设（大小写不敏感）；未知/空 ID 安全回落到 Default。</summary>
    public static ThemePaletteDefinition Get(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            string needle = id.Trim();
            for (var i = 0; i < All.Count; i++)
                if (string.Equals(All[i].Id, needle, StringComparison.OrdinalIgnoreCase))
                    return All[i];
        }
        return DefaultPalette;
    }

    public static string NormalizeId(string? id) => Get(id).Id;

    /// <summary>配色预设卡片副标：Catppuccin 用 Latte/Mocha，Tokyo Night 用 Day/Night，其余用 Light/Dark。</summary>
    public static string GetSubtitle(string? id, bool isDark)
    {
        return Get(id).Id switch
        {
            "Catppuccin" => isDark ? "Mocha" : "Latte",
            "TokyoNight" => isDark ? "Night" : "Day",
            _ => isDark ? "Dark" : "Light",
        };
    }

    public static ThemePaletteColors Resolve(string? id, bool isDark) =>
        isDark ? Get(id).Dark : Get(id).Light;

    public static bool TryParseHex(string? hex, out ThemeRgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#') span = span[1..];
        if (span.Length == 6)
        {
            if (!TryParseByte(span[0..2], out byte r) || !TryParseByte(span[2..4], out byte g) ||
                !TryParseByte(span[4..6], out byte b))
                return false;
            color = new ThemeRgbColor(255, r, g, b);
            return true;
        }
        if (span.Length == 8)
        {
            if (!TryParseByte(span[0..2], out byte a) || !TryParseByte(span[2..4], out byte r) ||
                !TryParseByte(span[4..6], out byte g) || !TryParseByte(span[6..8], out byte b))
                return false;
            color = new ThemeRgbColor(a, r, g, b);
            return true;
        }
        return false;
    }

    public static ThemeRgbColor ParseHex(string hex) =>
        TryParseHex(hex, out ThemeRgbColor color)
            ? color
            : throw new FormatException($"Invalid hex color: {hex}");

    public static string ToHex(ThemeRgbColor color) =>
        $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    public static string WithAlpha(string hex, double alpha)
    {
        ThemeRgbColor color = ParseHex(hex);
        byte a = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255);
        return ToHex(color with { A = a });
    }

    /// <summary>在两个不透明颜色之间线性混合（t=0 取 a，t=1 取 b）。</summary>
    public static string Mix(string colorA, string colorB, double t)
    {
        ThemeRgbColor a = ParseHex(colorA);
        ThemeRgbColor b = ParseHex(colorB);
        double clamped = Math.Clamp(t, 0, 1);
        byte mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * clamped);
        return ToHex(new ThemeRgbColor(255, mix(a.R, b.R), mix(a.G, b.G), mix(a.B, b.B)));
    }

    /// <summary>WCAG 2.x 对比度（忽略 alpha，按 RGB 计算）。</summary>
    public static double ContrastRatio(string colorA, string colorB)
    {
        double la = RelativeLuminance(ParseHex(colorA));
        double lb = RelativeLuminance(ParseHex(colorB));
        double lighter = Math.Max(la, lb);
        double darker = Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(ThemeRgbColor color)
    {
        static double Channel(byte value)
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static bool TryParseByte(ReadOnlySpan<char> span, out byte value) =>
        byte.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
}
