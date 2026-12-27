using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class GalgameCharacterViewModelTest
{
    private GalgameCharacterViewModel _viewModel = null!;
    private Mock<IGalgameCollectionService> _galgameService = null!;
    private Mock<IInfoService> _infoService = null!;

    [SetUp]
    public void SetUp()
    {
        _galgameService = new Mock<IGalgameCollectionService>();
        _galgameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        _infoService = new Mock<IInfoService>();
        _viewModel = new GalgameCharacterViewModel(
            Mock.Of<INavigationService>(),
            _galgameService.Object,
            _infoService.Object);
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

    [Test]
    public void Edit_InitializesExternalIdInputsFromStoredIds()
    {
        GalgameCharacter character = NewCharacter("1173", "123");
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        _viewModel.EditCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditing, Is.True);
            Assert.That(_viewModel.EditableBangumiId, Is.EqualTo("1173"));
            Assert.That(_viewModel.EditableVndbId, Is.EqualTo("123"));
        });
    }

    [Test]
    public async Task Save_UrlInputsNormalizePersistAndRefreshLinks()
    {
        GalgameCharacter character = NewCharacter(null, null);
        Galgame game = new("game");
        game.Characters.Add(character);
        _galgameService.Object.Galgames.Add(game);
        _galgameService.Setup(x => x.SaveGalgameAsync(game)).Returns(Task.CompletedTask);
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });
        _viewModel.EditCommand.Execute(null);
        _viewModel.EditableBangumiId = "https://bgm.tv/character/1173?from=game";
        _viewModel.EditableVndbId = "https://vndb.org/C123#info";

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(character.Ids[(int)RssType.Bangumi], Is.EqualTo("1173"));
            Assert.That(character.Ids[(int)RssType.Vndb], Is.EqualTo("123"));
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/character/1173"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/c123"));
            Assert.That(_viewModel.IsEditing, Is.False);
        });
        _galgameService.Verify(x => x.SaveGalgameAsync(game), Times.Once);
    }

    [Test]
    public async Task Save_EmptyInputsClearBindings()
    {
        GalgameCharacter character = NewCharacter("1173", "123");
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });
        _viewModel.EditCommand.Execute(null);
        _viewModel.EditableBangumiId = string.Empty;
        _viewModel.EditableVndbId = " ";

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(character.Ids[(int)RssType.Bangumi], Is.Null);
            Assert.That(character.Ids[(int)RssType.Vndb], Is.Null);
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);
            Assert.That(_viewModel.IsEditing, Is.False);
        });
    }

    [Test]
    public async Task Save_InvalidInputKeepsEditingAndOldIdsAndReportsWarning()
    {
        GalgameCharacter character = NewCharacter("1173", "123");
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });
        _viewModel.EditCommand.Execute(null);
        _viewModel.EditableBangumiId = "https://bgm.tv/character/1173";
        _viewModel.EditableVndbId = "cc123";

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(character.Ids[(int)RssType.Bangumi], Is.EqualTo("1173"));
            Assert.That(character.Ids[(int)RssType.Vndb], Is.EqualTo("123"));
            Assert.That(_viewModel.EditableBangumiId, Is.EqualTo("https://bgm.tv/character/1173"));
            Assert.That(_viewModel.EditableVndbId, Is.EqualTo("cc123"));
            Assert.That(_viewModel.IsEditing, Is.True);
            Assert.That(_viewModel.HasExternalIdError, Is.True);
        });
        _galgameService.Verify(x => x.SaveGalgameAsync(It.IsAny<Galgame>()), Times.Never);
        _infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
    }

    [Test]
    public async Task Save_InvalidBangumiUsesCharacterSpecificMessage()
    {
        GalgameCharacter character = NewCharacter("1173", "123");
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });
        _viewModel.EditCommand.Execute(null);
        _viewModel.EditableBangumiId = "https://bgm.tv/person/1173";
        _viewModel.EditableVndbId = "123";
        string expectedMessage = "ExternalId_InvalidBangumiCharacter".GetLocalized();

        await _viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.ExternalIdError, Is.EqualTo(expectedMessage));
            Assert.That(_viewModel.ExternalIdError,
                Is.Not.EqualTo("ExternalId_InvalidBangumi".GetLocalized()));
        });
        _infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), expectedMessage,
            It.IsAny<int?>()), Times.Once);
    }

    [Test]
    public async Task OnNavigatedTo_ClearsPreviousExternalIdError()
    {
        GalgameCharacter first = NewCharacter("1173", "123");
        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = first });
        _viewModel.EditCommand.Execute(null);
        _viewModel.EditableBangumiId = "invalid";
        await _viewModel.SaveCommand.ExecuteAsync(null);
        Assert.That(_viewModel.HasExternalIdError, Is.True);

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter
        {
            GalgameCharacter = NewCharacter("42", null),
        });

        Assert.That(_viewModel.ExternalIdError, Is.Empty);
    }

    [TestCase("", Microsoft.UI.Xaml.Visibility.Collapsed)]
    [TestCase("   ", Microsoft.UI.Xaml.Visibility.Collapsed)]
    [TestCase("简介内容", Microsoft.UI.Xaml.Visibility.Visible)]
    public void OnNavigatedTo_SetsSummaryVisibilityFromContent(string summary, Microsoft.UI.Xaml.Visibility expected)
    {
        GalgameCharacter character = NewCharacter("44654", null);
        character.Summary = summary;

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.That(_viewModel.IsSummaryVisible, Is.EqualTo(expected));
    }

    [Test]
    public void OnNavigatedTo_PopulatesVoiceActorsAndOwningAndExternalAppearances()
    {
        Galgame owningGame = new("春色桜瀬");
        owningGame.Ids[(int)RssType.Bangumi] = "105948";
        GalgameCharacter character = NewCharacter("44654", null);
        character.Relation = "主角";
        character.Actors.Add(new CharacterActorRef { Name = "たかはし智秋", BangumiId = "4604" });
        character.Appearances.Add(new CharacterAppearanceRef
        {
            Name = "春色桜瀬",
            BangumiId = "105948",
            Staff = "主角",
        });
        character.Appearances.Add(new CharacterAppearanceRef
        {
            Name = "Other Game",
            BangumiId = "99999",
            Staff = "配角",
        });
        owningGame.Characters.Add(character);
        _galgameService.Object.Galgames.Add(owningGame);

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.CanRefreshCharacter, Is.True);
            Assert.That(_viewModel.VoiceActors, Has.Count.EqualTo(1));
            Assert.That(_viewModel.VoiceActors[0].IsInLibrary, Is.False);
            Assert.That(_viewModel.VoiceActors[0].ExternalUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/4604"));
            Assert.That(_viewModel.Appearances, Has.Count.EqualTo(2));
            Assert.That(_viewModel.Appearances[0].IsInLibrary, Is.True);
            Assert.That(_viewModel.Appearances[0].LocalGame, Is.SameAs(owningGame));
            Assert.That(_viewModel.Appearances[1].IsInLibrary, Is.False);
            Assert.That(_viewModel.Appearances[1].ExternalUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/subject/99999"));
        });
    }

    [Test]
    public void OnNavigatedTo_SkipsPlaceholderNoVoiceActor()
    {
        GalgameCharacter character = NewCharacter("16501", null);
        character.Actors.Add(new CharacterActorRef { Name = "没有人", BangumiId = "16194" });
        character.Actors.Add(new CharacterActorRef { Name = "Real VA", BangumiId = "4604" });

        _viewModel.OnNavigatedTo(new GalgameCharacterPageNavParameter { GalgameCharacter = character });

        Assert.That(_viewModel.VoiceActors.Select(v => v.Actor.BangumiId), Is.EqualTo(new[] { "4604" }));
    }

    private static GalgameCharacter NewCharacter(string? bangumiId, string? vndbId)
    {
        GalgameCharacter character = new();
        character.Ids[(int)RssType.Bangumi] = bangumiId;
        character.Ids[(int)RssType.Vndb] = vndbId;
        return character;
    }
}
