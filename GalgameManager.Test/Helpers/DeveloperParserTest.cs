using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class DeveloperParserTest
{
    [Test]
    public void Parse_KnownCompanyNameContainingComma_ReturnsSingleCanonicalName()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("Akabei Soft2 Co., Ltd.");

        Assert.That(result, Is.EqualTo(new[] { "有限会社AKABEiSOFT2" }));
    }

    [Test]
    public void Parse_KnownCompanyNameContainingCommaAndAnotherDeveloper_ReturnsBoth()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("Akabei Soft2 Co., Ltd.,Daidai Inc.");

        Assert.That(result, Is.EquivalentTo(new[] { "有限会社AKABEiSOFT2", "Daidai Inc." }));
    }

    [Test]
    public void Parse_KnownCompanyNameContainingFullWidthCommaAndAnotherDeveloper_ReturnsBoth()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("Akabei Soft2 Co.， Ltd.、Daidai Inc.");

        Assert.That(result, Is.EquivalentTo(new[] { "有限会社AKABEiSOFT2", "Daidai Inc." }));
    }

    [Test]
    public void Parse_FullWidthLatinNameInMultipleDevelopers_ReturnsCanonicalNames()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("ＡＫＡＢＥＩ ＳＯＦＴ２ Co., Ltd.、Daidai Inc.");

        Assert.That(result, Is.EquivalentTo(new[] { "有限会社AKABEiSOFT2", "Daidai Inc." }));
    }

    [Test]
    public void Parse_LengthChangingFormKcCharacterAlongsideCommaCompany_PreservesBoth()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("Akabei Soft2 Co.， Ltd.、H℃(エイチドシー)");

        Assert.That(result, Is.EqualTo(new[] { "有限会社AKABEiSOFT2", "H℃(エイチドシー)" }));
    }

    [Test]
    public void Parse_LengthChangingFormKcCharacterAlongsideFullWidthCompany_PreservesBoth()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("ＡＫＡＢＥＩ ＳＯＦＴ２ Co., Ltd.、H℃(エイチドシー)");

        Assert.That(result, Is.EqualTo(new[] { "有限会社AKABEiSOFT2", "H℃(エイチドシー)" }));
    }

    [Test]
    public void Parse_CombiningAndExpandingCharsWithEqualLength_PreservesOriginalSegments()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("a\u0301、Akabei Soft2 Co., Ltd.、H℃(エイチドシー)");

        Assert.That(result, Is.EqualTo(new[] { "a\u0301", "有限会社AKABEiSOFT2", "H℃(エイチドシー)" }));
    }

    [Test]
    public void Parse_MultipleDevelopersWithMixedSeparators_ReturnsCanonicalNames()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("コットンソフト、Daidai Inc.，Whirlpool");

        Assert.That(result, Is.EquivalentTo(new[] { "コットンソフト", "Daidai Inc.", "ワールプール" }));
    }

    [Test]
    public void Parse_UnknownNamesArePreserved()
    {
        IReadOnlyList<string> result = DeveloperParser.Parse("Unknown Studio、Another Studio");

        Assert.That(result, Is.EqualTo(new[] { "Unknown Studio", "Another Studio" }));
    }

    [Test]
    public void Parse_AmbiguousAliasIsNotMappedToArbitraryProducer()
    {
        Assert.That(DeveloperParser.Parse("flat"), Is.EqualTo(new[] { "flat" }));
    }

    [Test]
    public void Parse_NormalizedWholeNameReturnsCanonicalName()
    {
        Assert.That(DeveloperParser.Parse(" Ｙａｍｉｔｓｕ "), Is.EqualTo(new[] { "闇雲通信" }));
    }

    [Test]
    public void Parse_NormalizedAliasInMultipleDevelopersReturnsCanonicalName()
    {
        Assert.That(DeveloperParser.Parse("Ｙａｍｉｔｓｕ、Daidai Inc."),
            Is.EquivalentTo(new[] { "闇雲通信", "Daidai Inc." }));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(Galgame.DefaultString)]
    public void Parse_EmptyOrDefaultReturnsNoNames(string? value)
    {
        Assert.That(DeveloperParser.Parse(value), Is.Empty);
    }

    [Test]
    public void Join_FiltersBlankAndDefaultAndTrims()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DeveloperParser.Join([" SMEE ", "", "  ", Galgame.DefaultString, "HOOKSOFT"]),
                Is.EqualTo("SMEE,HOOKSOFT"));
            Assert.That(DeveloperParser.Join(null), Is.EqualTo(Galgame.DefaultString));
            Assert.That(DeveloperParser.Join([" ", Galgame.DefaultString]), Is.EqualTo(Galgame.DefaultString));
        });
    }
}
