using GalgameManager.ViewModels;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class ExternalWebsiteStateTest
{
    [Test]
    public void NoUrisHidesAllExternalWebsiteButtons()
    {
        ExternalWebsiteState state = new();

        Assert.Multiple(() =>
        {
            Assert.That(state.AvailableWebsiteCount, Is.Zero);
            Assert.That(state.CanOpenInExternalWebsite, Is.False);
            Assert.That(state.CanOpenInMultipleWebsites, Is.False);
            Assert.That(state.ShowSingleBgmButton, Is.False);
            Assert.That(state.ShowSingleVndbButton, Is.False);
            Assert.That(state.ShowSingleSteamButton, Is.False);
        });
    }

    [TestCase(true, false, false, true, false, false)]
    [TestCase(false, true, false, false, true, false)]
    [TestCase(false, false, true, false, false, true)]
    public void SingleUriShowsOnlyMatchingDirectButton(
        bool hasBgm,
        bool hasVndb,
        bool hasSteam,
        bool expectedBgm,
        bool expectedVndb,
        bool expectedSteam)
    {
        ExternalWebsiteState state = new();
        state.SetUris(
            hasBgm ? new Uri("https://bgm.tv/subject/1") : null,
            hasVndb ? new Uri("https://vndb.org/v2") : null,
            hasSteam ? new Uri("https://store.steampowered.com/app/3") : null);

        Assert.Multiple(() =>
        {
            Assert.That(state.AvailableWebsiteCount, Is.EqualTo(1));
            Assert.That(state.CanOpenInExternalWebsite, Is.True);
            Assert.That(state.CanOpenInMultipleWebsites, Is.False);
            Assert.That(state.ShowSingleBgmButton, Is.EqualTo(expectedBgm));
            Assert.That(state.ShowSingleVndbButton, Is.EqualTo(expectedVndb));
            Assert.That(state.ShowSingleSteamButton, Is.EqualTo(expectedSteam));
        });
    }

    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, true, true)]
    public void MultipleUrisShowDropdownAndHideDirectButtons(bool hasBgm, bool hasVndb, bool hasSteam)
    {
        ExternalWebsiteState state = new();
        state.SetUris(
            hasBgm ? new Uri("https://bgm.tv/subject/1") : null,
            hasVndb ? new Uri("https://vndb.org/v2") : null,
            hasSteam ? new Uri("https://store.steampowered.com/app/3") : null);

        Assert.Multiple(() =>
        {
            Assert.That(state.AvailableWebsiteCount, Is.GreaterThan(1));
            Assert.That(state.CanOpenInExternalWebsite, Is.True);
            Assert.That(state.CanOpenInMultipleWebsites, Is.True);
            Assert.That(state.ShowSingleBgmButton, Is.False);
            Assert.That(state.ShowSingleVndbButton, Is.False);
            Assert.That(state.ShowSingleSteamButton, Is.False);
        });
    }

    [Test]
    public void SetUrisRefreshesFromDropdownToSingleButton()
    {
        ExternalWebsiteState state = new();
        state.SetUris(
            new Uri("https://bgm.tv/subject/1"),
            new Uri("https://vndb.org/v2"),
            new Uri("https://store.steampowered.com/app/3"));
        Assert.That(state.CanOpenInMultipleWebsites, Is.True);

        state.SetUris(null, null, new Uri("https://store.steampowered.com/app/3"));

        Assert.Multiple(() =>
        {
            Assert.That(state.AvailableWebsiteCount, Is.EqualTo(1));
            Assert.That(state.CanOpenInMultipleWebsites, Is.False);
            Assert.That(state.ShowSingleBgmButton, Is.False);
            Assert.That(state.ShowSingleVndbButton, Is.False);
            Assert.That(state.ShowSingleSteamButton, Is.True);
        });
    }
}
