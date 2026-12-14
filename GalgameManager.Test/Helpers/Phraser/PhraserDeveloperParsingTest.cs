using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Helpers.Phraser;

[TestFixture]
public class PhraserDeveloperParsingTest
{
    [Test]
    public void Bgm_ArrayDeveloperInfo_JoinsCompanyNames()
    {
        JToken info = JArray.Parse("[{\"v\":\"SMEE\"},{\"v\":\"HOOKSOFT\"}]");

        Assert.That(BgmPhraser.ParseDeveloperInfo(info), Is.EqualTo("SMEE,HOOKSOFT"));
    }

    [Test]
    public void Bgm_StringDeveloperInfo_PreservesCompanyName()
    {
        JToken info = new JValue("コットンソフト、Daidai Inc.");

        Assert.That(BgmPhraser.ParseDeveloperInfo(info), Is.EqualTo("コットンソフト、Daidai Inc."));
    }

    [Test]
    public void Bgm_EmptyOrBlankDeveloperInfo_ReturnsDefault()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BgmPhraser.ParseDeveloperInfo(null), Is.EqualTo(Galgame.DefaultString));
            Assert.That(BgmPhraser.ParseDeveloperInfo(JArray.Parse("[]")), Is.EqualTo(Galgame.DefaultString));
            Assert.That(BgmPhraser.ParseDeveloperInfo(JArray.Parse("[{\"v\":\"\"},{\"v\":\"  \"},{}]")),
                Is.EqualTo(Galgame.DefaultString));
            Assert.That(BgmPhraser.ParseDeveloperInfo(new JValue("   ")), Is.EqualTo(Galgame.DefaultString));
        });
    }

    [Test]
    public void Bgm_NonObjectArrayEntries_DoesNotThrowAndExtractsStrings()
    {
        JToken info = JArray.Parse("[\"SMEE\", null, {\"v\":\" HOOKSOFT \"}]");

        Assert.That(BgmPhraser.ParseDeveloperInfo(info), Is.EqualTo("SMEE,HOOKSOFT"));
    }

    [Test]
    public void Steam_MultipleDevelopers_PreservesAllCompanies()
    {
        Assert.That(SteamParser.ParseDevelopers(["SMEE", "HOOKSOFT"]), Is.EqualTo("SMEE,HOOKSOFT"));
    }

    [Test]
    public void Steam_NoOrBlankDevelopers_ReturnsDefault()
    {
        Assert.That(SteamParser.ParseDevelopers(null), Is.EqualTo(Galgame.DefaultString));
        Assert.That(SteamParser.ParseDevelopers([]), Is.EqualTo(Galgame.DefaultString));
        Assert.That(SteamParser.ParseDevelopers([" ", ""]), Is.EqualTo(Galgame.DefaultString));
    }

    [Test]
    public void Steam_MixedDevelopersWithBlanks_TrimsAndDropsEmpty()
    {
        Assert.That(SteamParser.ParseDevelopers([" SMEE ", " ", "HOOKSOFT "]), Is.EqualTo("SMEE,HOOKSOFT"));
    }
}
