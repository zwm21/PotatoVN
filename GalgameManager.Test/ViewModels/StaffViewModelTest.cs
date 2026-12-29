using System.Collections.ObjectModel;
using System.Collections.Specialized;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class StaffViewModelTest
{
    private StaffViewModel _viewModel = null!;
    private Mock<IStaffService> _staffService = null!;
    private Mock<IInfoService> _infoService = null!;
    private string _tempCacheDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempCacheDir = Path.Combine(Path.GetTempPath(), $"pvn-staff-vm-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempCacheDir);
        Mock<INavigationService> navigationService = new();
        Mock<IFilterService> filterService = new();
        _staffService = new Mock<IStaffService>();
        _infoService = new Mock<IInfoService>();
        _viewModel = new StaffViewModel(navigationService.Object, filterService.Object, _staffService.Object,
            _infoService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
    }

    [TearDown]
    public void TearDown()
    {
        ExternalPersonWorksCache.ClearMemoryCache(_tempCacheDir);
        if (Directory.Exists(_tempCacheDir))
            Directory.Delete(_tempCacheDir, recursive: true);
    }

    [Test]
    public void OnNavigatedTo_NoValidIdsHidesAllExternalWebsiteButtons()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "-1";
        staff.Ids[(int)RssType.Vndb] = "invalid";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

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
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/1173"));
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
        Staff staff = new();
        staff.Ids[(int)RssType.Vndb] = "s123";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri, Is.Null);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s123"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.True);
        });
    }

    [Test]
    public void OnNavigatedTo_BothBangumiAndVndbShowsDropdownButton()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        staff.Ids[(int)RssType.Vndb] = "123";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/1173"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s123"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.True);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_SameStaffInstanceRefreshesUpdatedIds()
    {
        Staff staff = new();
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);

        staff.Ids[(int)RssType.Vndb] = "s99";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.CanOpenInVndb, Is.True);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.True);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s99"));
        });
    }

    [Test]
    public void EditStaff_InitializesExternalIdInputsFromStoredIds()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "7418";
        staff.Ids[(int)RssType.Vndb] = "s123";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        _viewModel.EditStaffCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsEditing, Is.True);
            Assert.That(_viewModel.EditableBangumiId, Is.EqualTo("7418"));
            Assert.That(_viewModel.EditableVndbId, Is.EqualTo("s123"));
        });
    }

    [Test]
    public void SaveStaff_UrlInputsNormalizePersistAndRefreshLinks()
    {
        Staff staff = new();
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        _viewModel.EditStaffCommand.Execute(null);
        _viewModel.EditableBangumiId = "https://bangumi.tv/person/7418?tab=profile";
        _viewModel.EditableVndbId = "https://vndb.org/S123#works";

        _viewModel.SaveStaffCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(staff.Ids[(int)RssType.Bangumi], Is.EqualTo("7418"));
            Assert.That(staff.Ids[(int)RssType.Vndb], Is.EqualTo("s123"));
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/7418"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s123"));
            Assert.That(_viewModel.IsEditing, Is.False);
        });
        _staffService.Verify(x => x.Save(staff, true), Times.Once);
    }

    [Test]
    public void SaveStaff_EmptyInputsClearBindings()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "7418";
        staff.Ids[(int)RssType.Vndb] = "s123";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        _viewModel.EditStaffCommand.Execute(null);
        _viewModel.EditableBangumiId = " ";
        _viewModel.EditableVndbId = string.Empty;

        _viewModel.SaveStaffCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(staff.Ids[(int)RssType.Bangumi], Is.Null);
            Assert.That(staff.Ids[(int)RssType.Vndb], Is.Null);
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);
            Assert.That(_viewModel.IsEditing, Is.False);
        });
        _staffService.Verify(x => x.Save(staff, true), Times.Once);
    }

    [Test]
    public void SaveStaff_InvalidInputKeepsEditingAndOldIdsAndReportsWarning()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "7418";
        staff.Ids[(int)RssType.Vndb] = "s123";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        _viewModel.EditStaffCommand.Execute(null);
        _viewModel.EditableBangumiId = "https://bgm.tv/subject/7418";
        _viewModel.EditableVndbId = "https://vndb.org/p123";

        _viewModel.SaveStaffCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(staff.Ids[(int)RssType.Bangumi], Is.EqualTo("7418"));
            Assert.That(staff.Ids[(int)RssType.Vndb], Is.EqualTo("s123"));
            Assert.That(_viewModel.EditableBangumiId, Is.EqualTo("https://bgm.tv/subject/7418"));
            Assert.That(_viewModel.EditableVndbId, Is.EqualTo("https://vndb.org/p123"));
            Assert.That(_viewModel.IsEditing, Is.True);
            Assert.That(_viewModel.HasExternalIdError, Is.True);
        });
        _staffService.Verify(x => x.Save(It.IsAny<Staff>(), It.IsAny<bool>()), Times.Never);
        _infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
    }

    [Test]
    public void OnNavigatedTo_ClearsPreviousExternalIdError()
    {
        Staff first = new();
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = first });
        _viewModel.EditStaffCommand.Execute(null);
        _viewModel.EditableBangumiId = "invalid";
        _viewModel.SaveStaffCommand.Execute(null);
        Assert.That(_viewModel.HasExternalIdError, Is.True);

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = new() });

        Assert.That(_viewModel.ExternalIdError, Is.Empty);
    }

    [Test]
    public void RefreshStaff_VisibilityRequiresValidIdAndNonEditingState()
    {
        Staff staff = new();
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        Assert.That(_viewModel.CanRefreshStaff, Is.False);

        staff.Ids[(int)RssType.Bangumi] = "1173";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        Assert.That(_viewModel.CanRefreshStaff, Is.True);

        staff.Ids[(int)RssType.Bangumi] = null;
        staff.Ids[(int)RssType.Vndb] = "s123";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        Assert.That(_viewModel.CanRefreshStaff, Is.True);

        _viewModel.EditStaffCommand.Execute(null);
        Assert.That(_viewModel.CanRefreshStaff, Is.False);
    }

    [Test]
    public async Task RefreshStaff_PrefersBangumiAndRefreshesDisplayedFields()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        staff.Ids[(int)RssType.Vndb] = "s123";
        staff.Career.Add(Career.Writer);
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        _staffService.Setup(x => x.ParseStaffAsync(staff, RssType.Bangumi)).Returns(() =>
        {
            staff.Ids[(int)RssType.Bangumi] = "999";
            staff.Ids[(int)RssType.Vndb] = "s999";
            staff.Career.Clear();
            staff.Career.Add(Career.Painter);
            return Task.FromResult(staff);
        });

        await _viewModel.RefreshStaffCommand.ExecuteAsync(null);

        _staffService.Verify(x => x.ParseStaffAsync(staff, RssType.Bangumi), Times.Once);
        _staffService.Verify(x => x.ParseStaffAsync(staff, RssType.Vndb), Times.Never);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.CareerString, Is.EqualTo(Career.Painter.GetLocalized()));
            Assert.That(_viewModel.Careers.Single(x => x.Career == Career.Painter).IsChecked, Is.True);
            Assert.That(_viewModel.Careers.Single(x => x.Career == Career.Writer).IsChecked, Is.False);
            Assert.That(_viewModel.BangumiId, Is.EqualTo("999"));
            Assert.That(_viewModel.VndbId, Is.EqualTo("s999"));
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/999"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s999"));
            Assert.That(_viewModel.IsRefreshing, Is.False);
        });
        _infoService.Verify(x => x.Info(InfoBarSeverity.Success, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
    }

    [Test]
    public async Task RefreshStaff_UsesVndbWhenBangumiIdIsMissing()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Vndb] = "s123";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        _staffService.Setup(x => x.ParseStaffAsync(staff, RssType.Vndb)).ReturnsAsync(staff);

        await _viewModel.RefreshStaffCommand.ExecuteAsync(null);

        _staffService.Verify(x => x.ParseStaffAsync(staff, RssType.Vndb), Times.Once);
        _staffService.Verify(x => x.ParseStaffAsync(staff, RssType.Bangumi), Times.Never);
    }

    [Test]
    public async Task RefreshStaff_ExceptionShowsWarningAndResetsRefreshingState()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        _staffService.Setup(x => x.ParseStaffAsync(staff, RssType.Bangumi))
            .ThrowsAsync(new InvalidOperationException("test"));

        await _viewModel.RefreshStaffCommand.ExecuteAsync(null);

        Assert.That(_viewModel.IsRefreshing, Is.False);
        _infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
        _infoService.Verify(x => x.DeveloperEvent(It.IsAny<InfoBarSeverity>(), It.IsAny<string?>(),
            It.IsAny<Exception?>()), Times.Once);
    }

    [Test]
    public async Task RefreshStaff_WhileRunningDisablesButtonAndDoesNotStartSecondRequest()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        TaskCompletionSource<Staff> completion = new();
        _staffService.Setup(x => x.ParseStaffAsync(staff, RssType.Bangumi)).Returns(completion.Task);

        Task firstRefresh = _viewModel.RefreshStaffCommand.ExecuteAsync(null);
        Task secondRefresh = _viewModel.RefreshStaffCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsRefreshing, Is.True);
            Assert.That(_viewModel.CanExecuteRefreshStaff, Is.False);
        });
        _staffService.Verify(x => x.ParseStaffAsync(staff, RssType.Bangumi), Times.Once);
        completion.SetResult(staff);
        await Task.WhenAll(firstRefresh, secondRefresh);
        Assert.That(_viewModel.IsRefreshing, Is.False);
    }

    [Test]
    public async Task RefreshStaff_WhenConcreteServiceReportsDetailsFailure_ShowsWarningInsteadOfSuccess()
    {
        Mock<IGalInfoPhraser> phraser = new();
        Mock<IGalStaffParser> staffParser = phraser.As<IGalStaffParser>();
        staffParser.Setup(x => x.GetStaffAsync(It.IsAny<Staff>()))
            .ThrowsAsync(new HttpRequestException("test"));
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser.Object,
        });
        StaffService concreteService = new(gameService.Object, new Mock<IBgTaskService>().Object,
            new Mock<ILocalSettingsService>().Object, _infoService.Object);
        StaffViewModel viewModel = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
            concreteService, _infoService.Object);
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        await viewModel.RefreshStaffCommand.ExecuteAsync(null);

        _infoService.Verify(x => x.Info(InfoBarSeverity.Warning, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Once);
        _infoService.Verify(x => x.Info(InfoBarSeverity.Success, It.IsAny<string?>(), It.IsAny<string?>(),
            It.IsAny<int?>()), Times.Never);
    }

    [Test]
    public async Task RefreshStaff_WhenStaffChangesDuringRequest_DoesNotRefreshCurrentDisplay()
    {
        Staff firstStaff = new();
        firstStaff.Ids[(int)RssType.Bangumi] = "1173";
        firstStaff.Career.Add(Career.Writer);
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = firstStaff });
        TaskCompletionSource<Staff> completion = new();
        _staffService.Setup(x => x.ParseStaffAsync(firstStaff, RssType.Bangumi)).Returns(completion.Task);

        Task refresh = _viewModel.RefreshStaffCommand.ExecuteAsync(null);
        Staff secondStaff = new();
        secondStaff.Ids[(int)RssType.Vndb] = "s222";
        secondStaff.Career.Add(Career.Painter);
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = secondStaff });
        bool careerStringChanged = false;
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StaffViewModel.CareerString)) careerStringChanged = true;
        };
        firstStaff.Ids[(int)RssType.Bangumi] = "999";
        firstStaff.Career.Clear();
        firstStaff.Career.Add(Career.Musician);

        completion.SetResult(firstStaff);
        await refresh;

        Assert.Multiple(() =>
        {
            Assert.That(careerStringChanged, Is.False);
            Assert.That(_viewModel.CareerString, Is.EqualTo(Career.Painter.GetLocalized()));
            Assert.That(_viewModel.BangumiId, Is.EqualTo("-"));
            Assert.That(_viewModel.VndbId, Is.EqualTo("s222"));
        });
    }

    [Test]
    public void OnNavigatedTo_CalledTwice_DoesNotDuplicateCareers()
    {
        Staff first = new();
        first.Career.Add(Career.Seiyu);
        Staff second = new();
        second.Career.Add(Career.Musician);

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = first });
        int initialCount = _viewModel.Careers.Count;
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = second });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Careers.Count, Is.EqualTo(initialCount));
            Assert.That(_viewModel.Careers.Single(c => c.Career == Career.Musician).IsChecked, Is.True);
            Assert.That(_viewModel.Careers.Single(c => c.Career == Career.Seiyu).IsChecked, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_BuildsSubtitleCollapsibleAliasesAndLocalRoleLabels()
    {
        Staff staff = new()
        {
            JapaneseName = "たかはし智秋",
            ChineseName = "高桥智秋",
            EnglishName = "Takahashi Chiaki",
            Aliases = ["A1", "A2", "A3", "A4", "A5", "A6", "A7"],
        };
        Galgame game = new("春色桜瀬");
        staff.AddGame(game, [Career.Seiyu, Career.Musician, Career.Unknown]);

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.NameSubtitle, Is.EqualTo("高桥智秋 / Takahashi Chiaki"));
            Assert.That(_viewModel.VisibleAliases, Has.Count.EqualTo(6));
            Assert.That(_viewModel.HasMoreAliases, Is.True);
            Assert.That(_viewModel.LocalWorkItems, Has.Count.EqualTo(1));
            Assert.That(_viewModel.LocalWorkItems[0].RoleLabels, Has.Count.EqualTo(2));
        });

        _viewModel.ToggleAliasesCommand.Execute(null);
        Assert.That(_viewModel.VisibleAliases, Has.Count.EqualTo(7));
    }

    [Test]
    public void CareerString_FiltersUnknownAndFallsBackToDash()
    {
        Staff mixed = new();
        mixed.Career.Add(Career.Seiyu);
        mixed.Career.Add(Career.Unknown);
        mixed.Career.Add(Career.Musician);
        mixed.Career.Add(Career.Seiyu);
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = mixed });

        Assert.That(_viewModel.CareerString,
            Is.EqualTo($"{Career.Seiyu.GetLocalized()}, {Career.Musician.GetLocalized()}"));

        Staff onlyUnknown = new();
        onlyUnknown.Career.Add(Career.Unknown);
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = onlyUnknown });

        Assert.That(_viewModel.CareerString, Is.EqualTo("-"));
    }

    [Test]
    public async Task ShowMoreWorks_AppendsIncrementallyWithoutClearingExistingItems()
    {
        List<PersonCharacterDto> chars = Enumerable.Range(1, 15)
            .Select(i => new PersonCharacterDto
            {
                id = i,
                type = 1,
                name = $"Char{i}",
                staff = "主角",
                subject_id = 700000 + i,
                subject_type = 4,
                subject_name = $"Game{i}",
            })
            .ToList();
        Mock<IBgmApi> bgmApi = new();
        bgmApi.Setup(x => x.GetPersonCharactersAsync(987654)).ReturnsAsync(chars);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(987654)).ReturnsAsync([]);
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline test"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object);

        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });

        string prevLocalData = Environment.GetEnvironmentVariable("POTATOVN_LOCALDATA_PATH") ?? string.Empty;
        string tempRoot = Path.Combine(Path.GetTempPath(), $"pvn-staff-vm-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        Environment.SetEnvironmentVariable("POTATOVN_LOCALDATA_PATH", tempRoot);
        try
        {
            StaffViewModel vm = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
                _staffService.Object, _infoService.Object, gameService.Object)
            {
                WorksCacheFolderOverride = _tempCacheDir,
            };
            Staff staff = new();
            staff.Ids[(int)RssType.Bangumi] = "987654";

            vm.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
            for (int i = 0; i < 40 && vm.IsLoadingOtherWorks; i++)
                await Task.Delay(25);

            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(12));
            StaffExternalGameWork[] initialSnapshot = vm.VisibleOtherWorks.ToArray();
            List<NotifyCollectionChangedAction> actions = [];
            vm.VisibleOtherWorks.CollectionChanged += (_, e) => actions.Add(e.Action);

            vm.ShowMoreWorksCommand.Execute(null);

            Assert.Multiple(() =>
            {
                Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(15));
                Assert.That(vm.HasMoreOtherWorks, Is.False);
                Assert.That(vm.CanShowAllOtherWorks, Is.False);
                Assert.That(actions, Does.Not.Contain(NotifyCollectionChangedAction.Reset));
                for (int i = 0; i < initialSnapshot.Length; i++)
                    Assert.That(vm.VisibleOtherWorks[i], Is.SameAs(initialSnapshot[i]));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("POTATOVN_LOCALDATA_PATH",
                string.IsNullOrEmpty(prevLocalData) ? null : prevLocalData);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task ShowAllWorks_ExpandsAllRemainingIncrementally()
    {
        List<PersonCharacterDto> chars = Enumerable.Range(1, 40)
            .Select(i => new PersonCharacterDto
            {
                id = i,
                type = 1,
                name = $"Char{i}",
                staff = "主角",
                subject_id = 800000 + i,
                subject_type = 4,
                subject_name = $"Game{i}",
            })
            .ToList();
        Mock<IBgmApi> bgmApi = new();
        bgmApi.Setup(x => x.GetPersonCharactersAsync(987655)).ReturnsAsync(chars);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(987655)).ReturnsAsync([]);
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline test"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object);

        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });

        StaffViewModel vm = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
            _staffService.Object, _infoService.Object, gameService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "987655";

        vm.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        for (int i = 0; i < 40 && vm.IsLoadingOtherWorks; i++)
            await Task.Delay(25);

        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(12));
            Assert.That(vm.HasMoreOtherWorks, Is.True);
            Assert.That(vm.CanShowAllOtherWorks, Is.True);
        });

        StaffExternalGameWork[] initialSnapshot = vm.VisibleOtherWorks.ToArray();
        List<NotifyCollectionChangedAction> actions = [];
        vm.VisibleOtherWorks.CollectionChanged += (_, e) => actions.Add(e.Action);

        vm.ShowAllWorksCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.VisibleOtherWorks, Has.Count.EqualTo(40));
            Assert.That(vm.HasMoreOtherWorks, Is.False);
            Assert.That(vm.CanShowAllOtherWorks, Is.False);
            Assert.That(actions, Does.Not.Contain(NotifyCollectionChangedAction.Reset));
            for (int i = 0; i < initialSnapshot.Length; i++)
                Assert.That(vm.VisibleOtherWorks[i], Is.SameAs(initialSnapshot[i]));
        });
    }

    [Test]
    public async Task LoadOtherWorks_FreshDiskCacheLoadsOfflineWithoutNetworkCall()
    {
        ExternalPersonWorksCache.Save(
            _tempCacheDir,
            ExternalPersonWorksKind.Staff,
            987656,
            [
                new PersonCharacterDto
                {
                    id = 1,
                    name = "Alice",
                    staff = "主角",
                    subject_id = 910001,
                    subject_type = 4,
                    subject_name = "CachedVoiceGame",
                },
            ],
            []);
        ExternalPersonWorksCache.ClearMemoryCache(_tempCacheDir);

        Mock<IBgmApi> bgmApi = new();
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline test"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object);
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });
        StaffViewModel vm = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
            _staffService.Object, _infoService.Object, gameService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "987656";
        vm.Staff = staff;

        await vm.LoadOtherWorksAsync(staff, forceRefresh: false);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "910001" }));
        });
        bgmApi.Verify(x => x.GetPersonCharactersAsync(It.IsAny<int>()), Times.Never);
        bgmApi.Verify(x => x.GetPersonSubjectsAsync(It.IsAny<int>()), Times.Never);
    }

    [Test]
    public async Task LoadOtherWorks_PartialSuccessShowsWorksWithoutPoisoningDiskCache()
    {
        Mock<IBgmApi> bgmApi = new();
        bgmApi.Setup(x => x.GetPersonCharactersAsync(987657)).ReturnsAsync(
        [
            new PersonCharacterDto
            {
                id = 2,
                name = "Bob",
                staff = "主角",
                subject_id = 920001,
                subject_type = 4,
                subject_name = "PartialGame",
            },
        ]);
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(987657)).ThrowsAsync(new HttpRequestException("offline"));
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object);
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });
        StaffViewModel vm = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
            _staffService.Object, _infoService.Object, gameService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "987657";
        vm.Staff = staff;

        await vm.LoadOtherWorksAsync(staff, forceRefresh: false);

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "920001" }));
            Assert.That(ExternalPersonWorksCache.TryGet(_tempCacheDir, ExternalPersonWorksKind.Staff, 987657), Is.Null);
        });
    }

    [Test]
    public async Task LoadOtherWorks_TimeoutRunsEndpointsInParallelAndRetryRecovers()
    {
        Mock<IBgmApi> bgmApi = new();
        bool hang = true;
        int charsStarted = 0;
        int subjectsStarted = 0;
        bgmApi.Setup(x => x.GetPersonCharactersAsync(987658)).Returns(() =>
        {
            Interlocked.Increment(ref charsStarted);
            return hang
                ? new TaskCompletionSource<List<PersonCharacterDto>>().Task
                : Task.FromResult<List<PersonCharacterDto>>([]);
        });
        bgmApi.Setup(x => x.GetPersonSubjectsAsync(987658)).Returns(() =>
        {
            Interlocked.Increment(ref subjectsStarted);
            return hang
                ? new TaskCompletionSource<List<PersonSubjectDto>>().Task
                : Task.FromResult<List<PersonSubjectDto>>(
                [
                    new PersonSubjectDto { id = 930001, type = 4, name = "RecoveredStaffGame", staff = "音乐" },
                ]);
        });
        bgmApi.Setup(x => x.GetGameAsync(It.IsAny<int>())).ThrowsAsync(new HttpRequestException("offline"));
        BgmPhraser phraser = new(new BgmPhraserData(null), bgmApi.Object)
        {
            PersonWorksTimeout = TimeSpan.FromMilliseconds(120),
        };
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame>());
        gameService.SetupGet(x => x.PhraserList).Returns(new Dictionary<int, IGalInfoPhraser>
        {
            [(int)RssType.Bangumi] = phraser,
        });
        StaffViewModel vm = new(new Mock<INavigationService>().Object, new Mock<IFilterService>().Object,
            _staffService.Object, _infoService.Object, gameService.Object)
        {
            WorksCacheFolderOverride = _tempCacheDir,
        };
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "987658";
        vm.Staff = staff;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await vm.LoadOtherWorksAsync(staff, forceRefresh: false);
        sw.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(charsStarted, Is.EqualTo(1));
            Assert.That(subjectsStarted, Is.EqualTo(1));
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(2000));
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.True);
        });

        hang = false;
        await vm.RetryLoadOtherWorksCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsLoadingOtherWorks, Is.False);
            Assert.That(vm.HasOtherWorksLoadFailed, Is.False);
            Assert.That(vm.VisibleOtherWorks.Select(w => w.BangumiId), Is.EqualTo(new[] { "930001" }));
        });
    }
}
