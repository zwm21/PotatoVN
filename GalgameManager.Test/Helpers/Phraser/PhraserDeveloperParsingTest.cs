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
    public void Steam_MultipleDevelopers_PreservesAllCompanies()
    {
        Assert.That(SteamParser.ParseDevelopers(["SMEE", "HOOKSOFT"]), Is.EqualTo("SMEE,HOOKSOFT"));
    }

    [Test]
    public void Steam_NoDevelopers_ReturnsDefault()
    {
        Assert.That(SteamParser.ParseDevelopers(null), Is.EqualTo(Galgame.DefaultString));
        Assert.That(SteamParser.ParseDevelopers([]), Is.EqualTo(Galgame.DefaultString));
    }
}
