using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class GalgameCharacterViewModelTest
{
    private GalgameCharacterViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _viewModel = new GalgameCharacterViewModel(
            Mock.Of<INavigationService>(),
            Mock.Of<IGalgameCollectionService>());
    }

    [Test]
    public void OnNavigatedTo_NoValidLinksHidesAllExternalWebsiteButtons()
    {
        GalgameCharacter character = NewCharacter("-1", "invalid");

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri, Is.Null);
            Assert.That(_viewModel.VndbUri, Is.Null);
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_OnlyBangumiShowsSingleBgmButton()
    {
        GalgameCharacter character = NewCharacter("1173", null);

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/character/1173"));
            Assert.That(_viewModel.VndbUri, Is.Null);
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.True);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_OnlyVndbShowsSingleVndbButton()
    {
        GalgameCharacter character = NewCharacter(null, "c123");

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri, Is.Null);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/c123"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.True);
        });
    }

    [Test]
    public void OnNavigatedTo_BothBangumiAndVndbShowsDropdownButton()
    {
        GalgameCharacter character = NewCharacter("1173", "c123");

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/character/1173"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/c123"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.True);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_SwitchingCharacterRefreshesExternalWebsiteState()
    {
        GalgameCharacter first = NewCharacter("1173", "c123");
        GalgameCharacter second = NewCharacter(null, "c456");
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = first });
        Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.True);

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = second });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Character, Is.SameAs(second));
            Assert.That(_viewModel.BgmUri, Is.Null);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/c456"));
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.True);
        });
    }

    [Test]
    public void OnNavigatedTo_SameCharacterInstanceRefreshesUpdatedIds()
    {
        GalgameCharacter character = NewCharacter(null, null);
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });
        Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);

        character.Ids[(int)RssType.Bangumi] = "42";
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/character/42"));
            Assert.That(_viewModel.ShowSingleBgmButton, Is.True);
        });
    }

    private static GalgameCharacter NewCharacter(string? bangumiId, string? vndbId)
    {
        GalgameCharacter character = new();
        character.Ids[(int)RssType.Bangumi] = bangumiId;
        character.Ids[(int)RssType.Vndb] = vndbId;
        return character;
    }
}
