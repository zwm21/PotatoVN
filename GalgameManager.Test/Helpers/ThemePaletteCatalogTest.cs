using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ThemePaletteCatalog"/> 测试：6 套预设 ID 唯一、Light/Dark 所有 Hex 合法可解析、
/// 未知 ID 安全回落到 Default、主色与对应文字色具备基本对比度。
/// </summary>
[TestFixture]
public class ThemePaletteCatalogTest
{
    private static readonly (string Name, Func<ThemePaletteColors, string> Selector)[] HexFields =
    [
        ("Background", c => c.Background),
        ("Card", c => c.Card),
        ("CardBorder", c => c.CardBorder),
        ("SubtleBorder", c => c.SubtleBorder),
        ("Muted", c => c.Muted),
        ("Text", c => c.Text),
        ("MutedText", c => c.MutedText),
        ("SubtleText", c => c.SubtleText),
        ("Hover", c => c.Hover),
        ("HoverStrong", c => c.HoverStrong),
        ("PillActive", c => c.PillActive),
        ("Primary", c => c.Primary),
        ("PrimaryForeground", c => c.PrimaryForeground),
        ("PrimaryText", c => c.PrimaryText),
        ("PrimarySoft", c => c.PrimarySoft),
        ("Coral", c => c.Coral),
        ("Success", c => c.Success),
        ("Warning", c => c.Warning),
        ("Destructive", c => c.Destructive),
        ("Heat0", c => c.Heat0),
        ("Heat1", c => c.Heat1),
        ("Heat2", c => c.Heat2),
        ("Heat3", c => c.Heat3),
        ("Heat4", c => c.Heat4),
        ("Chart1", c => c.Chart1),
        ("Chart2", c => c.Chart2),
        ("Chart3", c => c.Chart3),
        ("Chart4", c => c.Chart4),
        ("Chart5", c => c.Chart5),
        ("Chart6", c => c.Chart6),
        ("Chart7", c => c.Chart7),
        ("Chart8", c => c.Chart8),
    ];

    [Test]
    public void All_ContainsSixUniquePresets()
    {
        string[] ids = ThemePaletteCatalog.All.Select(p => p.Id).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(ids, Is.Unique);
            Assert.That(ids, Has.Length.EqualTo(6));
            Assert.That(ids, Is.EquivalentTo(new[]
            {
                "Default", "GitHub", "One", "Catppuccin", "TokyoNight", "Everforest",
            }));
            Assert.That(ids[0], Is.EqualTo(ThemePaletteCatalog.DefaultId));
        });
    }

    [Test]
    public void All_LightAndDarkHexValues_AreValid()
    {
        foreach (ThemePaletteDefinition palette in ThemePaletteCatalog.All)
        {
            foreach (ThemePaletteColors colors in new[] { palette.Light, palette.Dark })
            {
                foreach ((string name, Func<ThemePaletteColors, string> selector) in HexFields)
                {
                    string hex = selector(colors);
                    Assert.That(hex, Is.Not.Null.And.Not.Empty, $"{palette.Id}.{name} 缺少颜色");
                    Assert.That(ThemePaletteCatalog.TryParseHex(hex, out ThemeRgbColor _), Is.True,
                        $"{palette.Id}.{name} 不是合法 Hex：{hex}");
                }
            }
        }
    }

    [Test]
    public void Get_UnknownOrEmptyId_FallsBackToDefault()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ThemePaletteCatalog.Get(null).Id, Is.EqualTo(ThemePaletteCatalog.DefaultId));
            Assert.That(ThemePaletteCatalog.Get(string.Empty).Id, Is.EqualTo(ThemePaletteCatalog.DefaultId));
            Assert.That(ThemePaletteCatalog.Get("   ").Id, Is.EqualTo(ThemePaletteCatalog.DefaultId));
            Assert.That(ThemePaletteCatalog.Get("not-a-real-palette").Id, Is.EqualTo(ThemePaletteCatalog.DefaultId));
            Assert.That(ThemePaletteCatalog.NormalizeId("nope"), Is.EqualTo(ThemePaletteCatalog.DefaultId));
            Assert.That(ThemePaletteCatalog.Get("github").Id, Is.EqualTo("GitHub"));
        });
    }

    [Test]
    public void Resolve_ReturnsLightOrDarkColors()
    {
        ThemePaletteDefinition palette = ThemePaletteCatalog.Get("Catppuccin");

        Assert.Multiple(() =>
        {
            Assert.That(ThemePaletteCatalog.Resolve("Catppuccin", isDark: false), Is.SameAs(palette.Light));
            Assert.That(ThemePaletteCatalog.Resolve("Catppuccin", isDark: true), Is.SameAs(palette.Dark));
            Assert.That(ThemePaletteCatalog.Resolve("nope", isDark: true),
                Is.SameAs(ThemePaletteCatalog.Get(ThemePaletteCatalog.DefaultId).Dark));
        });
    }

    [Test]
    public void All_PrimaryAndTextColors_HaveBasicContrast()
    {
        foreach (ThemePaletteDefinition palette in ThemePaletteCatalog.All)
        {
            foreach ((string variant, ThemePaletteColors colors) in new[]
                     {
                         ("Light", palette.Light),
                         ("Dark", palette.Dark),
                     })
            {
                double primaryContrast = ThemePaletteCatalog.ContrastRatio(colors.Primary, colors.PrimaryForeground);
                double textContrast = ThemePaletteCatalog.ContrastRatio(colors.PrimaryText, colors.Background);
                Assert.Multiple(() =>
                {
                    Assert.That(primaryContrast, Is.GreaterThanOrEqualTo(3.0),
                        $"{palette.Id}.{variant} 主色与主色文字对比度不足：{primaryContrast:F2}");
                    Assert.That(textContrast, Is.GreaterThanOrEqualTo(4.5),
                        $"{palette.Id}.{variant} 主色文字与背景对比度不足：{textContrast:F2}");
                });
            }
        }
    }

    [Test]
    public void TryParseHex_HandlesRgbArgbAndInvalidValues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ThemePaletteCatalog.TryParseHex("#0D9488", out ThemeRgbColor rgb), Is.True);
            Assert.That(rgb, Is.EqualTo(new ThemeRgbColor(255, 0x0D, 0x94, 0x88)));
            Assert.That(ThemePaletteCatalog.TryParseHex("#1F0D9488", out ThemeRgbColor argb), Is.True);
            Assert.That(argb, Is.EqualTo(new ThemeRgbColor(0x1F, 0x0D, 0x94, 0x88)));
            Assert.That(ThemePaletteCatalog.TryParseHex("#12345", out _), Is.False);
            Assert.That(ThemePaletteCatalog.TryParseHex("#GGGGGG", out _), Is.False);
            Assert.That(ThemePaletteCatalog.TryParseHex(null, out _), Is.False);
        });
    }
}
